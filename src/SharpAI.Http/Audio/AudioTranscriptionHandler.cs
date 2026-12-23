namespace SharpAI.Http.Audio
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Text.Json.Nodes;
    using System.Threading;
    using System.Threading.Tasks;
    using SharpAI.Engines;
    using SharpAI.Http.Multipart;
    using SharpAI.Models;
    using SharpAI.Operations;
    using SharpAI.Prompts;
    using SyslogLogging;
    using WatsonWebserver.Core;

    /// <summary>
    /// OpenAI <c>/v1/audio/transcriptions</c> and <c>/v1/audio/translations</c> on an audio-capable chat model (one with
    /// an audio projector): the uploaded audio is given to the model with a speech-to-text instruction, the framing the
    /// model adds is removed (<see cref="TranscriptCleaner"/>), and the text is returned as json, text, verbose_json, srt,
    /// or vtt. Timestamps are segment-level only: one segment spans the audio. With <c>stream=true</c> the finished text is
    /// sent as one <c>transcript.text.delta</c> event followed by <c>transcript.text.done</c>. Methods write their own
    /// response and return null. Thread-safe.
    /// </summary>
    public sealed class AudioTranscriptionHandler
    {
        #region Public-Members

        /// <summary>
        /// Largest accepted audio upload in bytes. Minimum 1; default 26214400 (25 MiB, as OpenAI).
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when below 1.</exception>
        public long MaxUploadBytes
        {
            get { return Interlocked.Read(ref _MaxUploadBytes); }
            set
            {
                if (value < 1) throw new ArgumentOutOfRangeException(nameof(MaxUploadBytes), "MaxUploadBytes must be at least 1.");
                Interlocked.Exchange(ref _MaxUploadBytes, value);
            }
        }

        #endregion

        #region Private-Members

        private const long _FormOverheadBytes = 1048576;
        // Small audio models (Ultravox on Llama 3.2 1B) follow short, natural instructions best; stricter wording such as
        // "reply with only the words spoken" made them loop or emit NUL tokens in testing. Their usual answer shape,
        // 'The speaker says: "..."', is removed afterwards by TranscriptCleaner.
        private const string _TranscribeSystem = "You transcribe speech.";
        private const string _TranslateSystem = "You transcribe speech and translate it into English.";
        private const string _TranscribeQuestion = "What does the speaker say?";
        private const string _TranslateQuestion = "What does the speaker say, in English?";

        private readonly IInferenceModels _Models;
        private readonly InferenceTransport _Transport;
        private readonly LoggingModule _Logging;
        private readonly string _Header = "[Audio] ";
        private long _MaxUploadBytes = 26214400;

        #endregion

        #region Constructors-and-Factories

        /// <summary>
        /// Create the handler.
        /// </summary>
        /// <param name="models">Host model policy; must not be null.</param>
        /// <param name="transport">Streaming transport; must not be null.</param>
        /// <param name="logging">Logging; must not be null.</param>
        /// <exception cref="ArgumentNullException">Thrown when an argument is null.</exception>
        public AudioTranscriptionHandler(IInferenceModels models, InferenceTransport transport, LoggingModule logging)
        {
            _Models = models ?? throw new ArgumentNullException(nameof(models));
            _Transport = transport ?? throw new ArgumentNullException(nameof(transport));
            _Logging = logging ?? throw new ArgumentNullException(nameof(logging));
        }

        #endregion

        #region Public-Methods

        /// <summary>
        /// Handle a transcription (<paramref name="translate"/> false) or translation (true) request.
        /// </summary>
        /// <param name="req">Request; must not be null.</param>
        /// <param name="translate">True to translate the speech into English.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>Null; the response is written directly.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="req"/> is null.</exception>
        public async Task<object?> HandleAsync(ApiRequest req, bool translate, CancellationToken token)
        {
            ArgumentNullException.ThrowIfNull(req);
            MultipartForm? form = await MultipartRequest.ReadFormAsync(req, MaxUploadBytes + _FormOverheadBytes, token).ConfigureAwait(false);
            if (form == null) return null;

            MultipartPart? file = form.Get("file");
            if (file == null || !file.IsFile || file.Data.Length == 0)
                return await HttpJson.SendErrorAsync(req, 400, "invalid_request_error", "'file' is a required audio file field.", "file", null, token).ConfigureAwait(false);
            if (file.Data.LongLength > MaxUploadBytes)
                return await HttpJson.SendErrorAsync(req, 413, "invalid_request_error", "The audio exceeds the maximum size of " + MaxUploadBytes.ToString(CultureInfo.InvariantCulture) + " bytes.", "file", "file_too_large", token).ConfigureAwait(false);
            string? modelName = form.GetText("model")?.Trim();
            if (String.IsNullOrEmpty(modelName))
                return await HttpJson.SendErrorAsync(req, 400, "invalid_request_error", "'model' is a required field.", "model", null, token).ConfigureAwait(false);

            string format = (form.GetText("response_format") ?? "json").Trim().ToLowerInvariant();
            if (format != "json" && format != "text" && format != "verbose_json" && format != "srt" && format != "vtt")
                return await HttpJson.SendErrorAsync(req, 400, "invalid_request_error", "'response_format' must be json, text, verbose_json, srt, or vtt.", "response_format", null, token).ConfigureAwait(false);
            float temperature = 0f;
            string? temperatureText = form.GetText("temperature");
            if (!String.IsNullOrWhiteSpace(temperatureText)
                && (!Single.TryParse(temperatureText, NumberStyles.Float, CultureInfo.InvariantCulture, out temperature) || temperature < 0 || temperature > 1))
                return await HttpJson.SendErrorAsync(req, 400, "invalid_request_error", "'temperature' must be a number between 0 and 1.", "temperature", null, token).ConfigureAwait(false);
            bool stream = String.Equals(form.GetText("stream")?.Trim(), "true", StringComparison.OrdinalIgnoreCase);
            if (stream && format != "json" && format != "text")
                return await HttpJson.SendErrorAsync(req, 400, "invalid_request_error", "Streaming supports response_format json or text only.", "stream", null, token).ConfigureAwait(false);
            string? language = translate ? null : form.GetText("language")?.Trim();
            string? prompt = form.GetText("prompt");

            ModelFile? modelFile = _Models.Find(modelName);
            if (modelFile == null)
                return await HttpJson.SendErrorAsync(req, 404, "invalid_request_error", "The model `" + modelName + "` does not exist or you do not have access to it.", "model", "model_not_found", token).ConfigureAwait(false);

            MediaInput audio = MediaInput.FromBytes(file.Data, file.ContentType);
            if (audio.Kind != MediaKindEnum.Audio)
                return await HttpJson.SendErrorAsync(req, 400, "invalid_request_error", "'file' is not audio. Supported audio: WAV, MP3, FLAC, OGG.", "file", null, token).ConfigureAwait(false);
            double? measured = AudioDuration.TryGetSeconds(file.Data);

            string enginePath = _Models.GetPath(modelFile);
            bool wasLoaded = _Models.IsLoaded(enginePath);
            LlamaSharpEngine engine = await _Models.LoadAsync(enginePath, token).ConfigureAwait(false);
            InferenceStatistics statistics = new InferenceStatistics(wasLoaded ? 0 : engine.LoadDurationNanoseconds);
            _Transport.Attach(req.Http, statistics);
            if (!engine.SupportsAudio)
                return await HttpJson.SendErrorAsync(req, 400, "invalid_request_error", "Model '" + modelName + "' does not accept audio. Use an audio-capable model whose repository includes an mmproj projector (for example Ultravox or Qwen2-Audio).", "model", null, token).ConfigureAwait(false);

            List<ChatMessage> messages = BuildMessages(audio, translate, TranscriptFormatter.LanguageName(language), prompt);
            ChatGenerationPlan plan = ChatGeneration.Prepare(_Models, engine, modelFile, modelName, new ChatGenerationOptions
            {
                Messages = messages,
                MaxTokens = OutputBudget(measured),
                Temperature = temperature,
                ReasoningMode = ReasoningModeEnum.Suppress
            });
            ChatGenerationResult result = await ChatGeneration.RunAsync(engine, plan, statistics, null, null, token).ConfigureAwait(false);
            string text = TranscriptCleaner.Clean(result.Content);
            SharpAI.Logging.JsonLog.Debug(_Logging, _Header + (translate ? "translated " : "transcribed ") + file.Data.Length.ToString(CultureInfo.InvariantCulture) + " bytes with " + modelName);

            double duration = measured ?? TranscriptFormatter.EstimateDuration(text);
            JsonObject usage = measured.HasValue
                ? new JsonObject { ["type"] = "duration", ["seconds"] = (int)Math.Ceiling(measured.Value) }
                : new JsonObject { ["type"] = "tokens", ["input_tokens"] = statistics.PromptTokens, ["output_tokens"] = statistics.CompletionTokens, ["total_tokens"] = statistics.PromptTokens + statistics.CompletionTokens };

            if (stream) return await StreamAsync(req, text, usage, token).ConfigureAwait(false);
            switch (format)
            {
                case "text":
                    return await HttpJson.SendTextAsync(req, 200, "text/plain; charset=utf-8", text + "\n", token).ConfigureAwait(false);
                case "srt":
                    return await HttpJson.SendTextAsync(req, 200, "text/plain; charset=utf-8", TranscriptFormatter.Srt(text, duration), token).ConfigureAwait(false);
                case "vtt":
                    return await HttpJson.SendTextAsync(req, 200, "text/vtt; charset=utf-8", TranscriptFormatter.Vtt(text, duration), token).ConfigureAwait(false);
                case "verbose_json":
                    string languageName = translate ? "english" : TranscriptFormatter.LanguageName(language) ?? "english";
                    return await HttpJson.SendJsonAsync(req, 200, TranscriptFormatter.VerboseJson(translate ? "translate" : "transcribe", languageName, duration, text, temperature, usage), token).ConfigureAwait(false);
                default:
                    return await HttpJson.SendJsonAsync(req, 200, new JsonObject { ["text"] = text, ["usage"] = usage }, token).ConfigureAwait(false);
            }
        }

        /// <summary>
        /// Build the prompt messages for one request.
        /// </summary>
        /// <param name="audio">Audio; must not be null.</param>
        /// <param name="translate">True to ask for an English translation.</param>
        /// <param name="language">Spoken language name, or null when unknown.</param>
        /// <param name="prompt">Caller context (earlier transcript or vocabulary), or null.</param>
        /// <returns>System and user messages; the user message carries the audio.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="audio"/> is null.</exception>
        public static List<ChatMessage> BuildMessages(MediaInput audio, bool translate, string? language, string? prompt)
        {
            ArgumentNullException.ThrowIfNull(audio);
            string system = translate ? _TranslateSystem : _TranscribeSystem;
            if (!translate && !String.IsNullOrWhiteSpace(language)) system += " The speech is in " + language + ".";
            // Phrased as vocabulary: framing the caller's prompt as "context" made small models answer it instead of the audio.
            if (!String.IsNullOrWhiteSpace(prompt)) system += " Words that may occur in the audio: " + prompt.Trim();
            string question = translate ? _TranslateQuestion : _TranscribeQuestion;
            return new List<ChatMessage>
            {
                new ChatMessage { Role = "system", Content = system, Timestamp = DateTime.UtcNow },
                new ChatMessage { Role = "user", Content = question, Media = new List<MediaInput> { audio }, Timestamp = DateTime.UtcNow }
            };
        }

        #endregion

        #region Private-Methods

        // About three tokens per second of speech plus headroom; unknown durations get a generous fixed budget.
        private static int OutputBudget(double? seconds)
        {
            if (!seconds.HasValue) return 1024;
            return (int)Math.Clamp(64 + Math.Ceiling(seconds.Value * 6), 64, 2048);
        }

        private async Task<object?> StreamAsync(ApiRequest req, string text, JsonObject usage, CancellationToken token)
        {
            req.Http.Response.StatusCode = 200;
            req.Http.Response.ContentType = Constants.EventStreamContentType;
            req.Http.Response.ServerSentEvents = true;
            JsonObject delta = new JsonObject { ["type"] = "transcript.text.delta", ["delta"] = text, ["logprobs"] = new JsonArray() };
            JsonObject done = new JsonObject { ["type"] = "transcript.text.done", ["text"] = text, ["logprobs"] = new JsonArray(), ["usage"] = usage };
            await _Transport.SendEvent(req, new ServerSentEvent { Event = "transcript.text.delta", Data = SharpAI.Http.Responses.ResponsesJson.Serialize(delta) }, false, token).ConfigureAwait(false);
            await _Transport.SendEvent(req, new ServerSentEvent { Event = "transcript.text.done", Data = SharpAI.Http.Responses.ResponsesJson.Serialize(done) }, true, token).ConfigureAwait(false);
            return null;
        }

        #endregion
    }
}
