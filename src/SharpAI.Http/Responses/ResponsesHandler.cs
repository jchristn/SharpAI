namespace SharpAI.Http.Responses
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.Globalization;
    using System.Text.Json.Nodes;
    using System.Threading;
    using System.Threading.Tasks;
    using SharpAI.Engines;
    using SharpAI.Models;
    using SharpAI.Operations;
    using SharpAI.Prompts;
    using SharpAI.Telemetry;
    using SyslogLogging;
    using WatsonWebserver.Core;

    /// <summary>
    /// OpenAI Responses API shared by both hosts: create (streaming and not), retrieve, delete, list input items,
    /// cancel, count input tokens, and compact. Generation runs through <see cref="ChatGeneration"/>, so reasoning, tools,
    /// JSON mode, media, and presets behave as in Chat Completions. Stored responses live in a host-owned
    /// <see cref="ResponseStore"/>, partitioned by the caller scope each method receives. Methods write their own
    /// response and return null. Thread-safe; request state is local.
    /// </summary>
    public sealed class ResponsesHandler
    {
        #region Public-Members

        /// <summary>
        /// Output budget when the request sets no <c>max_output_tokens</c> and no preset applies; lowered automatically to
        /// fit the context. Minimum 1; default 4096.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when below 1.</exception>
        public int DefaultMaxOutputTokens
        {
            get { return _DefaultMaxOutputTokens; }
            set
            {
                if (value < 1) throw new ArgumentOutOfRangeException(nameof(DefaultMaxOutputTokens), "DefaultMaxOutputTokens must be at least 1.");
                _DefaultMaxOutputTokens = value;
            }
        }

        /// <summary>
        /// Temperature when neither the request nor a preset sets one. Range 0 to 2; default 0.6.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when outside 0 to 2.</exception>
        public float DefaultTemperature
        {
            get { return _DefaultTemperature; }
            set
            {
                if (Single.IsNaN(value) || value < 0 || value > 2) throw new ArgumentOutOfRangeException(nameof(DefaultTemperature), "DefaultTemperature must be between 0 and 2.");
                _DefaultTemperature = value;
            }
        }

        /// <summary>
        /// Seed when the request sets none, or null for random sampling. Default null.
        /// </summary>
        public int? DefaultSeed
        {
            get { return _DefaultSeed; }
            set { _DefaultSeed = value; }
        }

        /// <summary>
        /// Output budget for the summary written by <c>/v1/responses/compact</c>. Minimum 64; default 1024.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when below 64.</exception>
        public int CompactionMaxTokens
        {
            get { return _CompactionMaxTokens; }
            set
            {
                if (value < 64) throw new ArgumentOutOfRangeException(nameof(CompactionMaxTokens), "CompactionMaxTokens must be at least 64.");
                _CompactionMaxTokens = value;
            }
        }

        /// <summary>
        /// The store holding <c>store: true</c> responses. Never null.
        /// </summary>
        public ResponseStore Store
        {
            get { return _Store; }
        }

        #endregion

        #region Private-Members

        private const string _CompactionInstruction =
            "You compress conversations. Summarize the conversation you are given so the summary can replace the original turns in a later request. "
            + "Keep the user's goals, preferences, facts, names, numbers, decisions, tool results that matter, and open questions. "
            + "Write concise notes in plain text. Output only the summary.";

        private readonly IInferenceModels _Models;
        private readonly InferenceTransport _Transport;
        private readonly LoggingModule _Logging;
        private readonly ResponseStore _Store;
        private readonly string _Header = "[Responses] ";
        private int _DefaultMaxOutputTokens = 4096;
        private float _DefaultTemperature = 0.6f;
        private int? _DefaultSeed;
        private int _CompactionMaxTokens = 1024;

        #endregion

        #region Constructors-and-Factories

        /// <summary>
        /// Create the handler.
        /// </summary>
        /// <param name="models">Host model policy; must not be null.</param>
        /// <param name="transport">Streaming transport; must not be null.</param>
        /// <param name="logging">Logging; must not be null.</param>
        /// <param name="store">Response store; must not be null.</param>
        /// <exception cref="ArgumentNullException">Thrown when an argument is null.</exception>
        public ResponsesHandler(IInferenceModels models, InferenceTransport transport, LoggingModule logging, ResponseStore store)
        {
            _Models = models ?? throw new ArgumentNullException(nameof(models));
            _Transport = transport ?? throw new ArgumentNullException(nameof(transport));
            _Logging = logging ?? throw new ArgumentNullException(nameof(logging));
            _Store = store ?? throw new ArgumentNullException(nameof(store));
        }

        #endregion

        #region Public-Methods

        /// <summary>
        /// <c>POST /v1/responses</c>.
        /// </summary>
        /// <param name="req">Request; must not be null.</param>
        /// <param name="scope">Caller scope for stored responses (for example the tenant id); null is treated as empty.</param>
        /// <param name="files">Resolver for <c>file_id</c> inputs bound to the same scope, or null when the host stores no files.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>Null; the response is written directly.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="req"/> is null.</exception>
        /// <exception cref="ArgumentException">Thrown for a malformed request (the host maps it to 400).</exception>
        /// <exception cref="NotSupportedException">Thrown for unsupported features (the host maps it to 400).</exception>
        public async Task<object?> CreateAsync(ApiRequest req, string? scope, IInputFileResolver? files, CancellationToken token)
        {
            ArgumentNullException.ThrowIfNull(req);
            ResponsesRequest request = ResponsesRequest.Parse(req.Http.Request.DataAsString);
            using Activity requestSpan = SharpAITelemetry.StartInference("chat", request.Model);

            JsonArray context = new JsonArray();
            if (request.PreviousResponseId != null)
            {
                StoredResponse? previous = _Store.Get(scope, request.PreviousResponseId);
                if (previous == null) return await PreviousNotFound(req, request.PreviousResponseId, token).ConfigureAwait(false);
                context = previous.ConversationItems();
            }
            JsonArray conversation = Concat(context, request.Input);
            if (conversation.Count == 0) throw new ArgumentException("'input' must contain at least one item.");

            ModelPreset? preset = _Models.FindPreset(request.Model);
            ModelFile? modelFile = _Models.Find(preset != null ? preset.ModelName : request.Model);
            if (modelFile == null) return await ModelNotFound(req, request.Model, token).ConfigureAwait(false);

            List<ChatMessage> messages = await ResponsesConversation.ToMessagesAsync(conversation, request.EffectiveInstructions, files, token).ConfigureAwait(false);
            string enginePath = _Models.GetPath(modelFile);
            bool wasLoaded = _Models.IsLoaded(enginePath);
            LlamaSharpEngine engine = await _Models.LoadAsync(enginePath, token).ConfigureAwait(false);
            InferenceStatistics statistics = new InferenceStatistics(wasLoaded ? 0 : engine.LoadDurationNanoseconds);
            _Transport.Attach(req.Http, statistics);
            if (!engine.SupportsGeneration)
                return await HttpJson.SendErrorAsync(req, 400, "invalid_request_error", "Model '" + request.Model + "' does not support text generation.", "model", null, token).ConfigureAwait(false);

            if (preset != null) ChatGeneration.ApplyPresetSystemPrompt(messages, preset.SystemPrompt);
            float temperature = request.Temperature ?? preset?.Temperature ?? _DefaultTemperature;
            ChatGenerationOptions options = new ChatGenerationOptions
            {
                Messages = messages,
                Tools = request.Tools,
                ToolsAllowed = request.ToolsAllowed,
                ToolsRequired = request.ToolsRequired,
                RequiredToolName = request.RequiredToolName,
                SingleToolCall = !request.ParallelToolCalls,
                MaxTokens = request.MaxOutputTokens ?? preset?.MaxTokens ?? _DefaultMaxOutputTokens,
                FitMaxTokensToContext = request.MaxOutputTokens == null,
                Temperature = temperature,
                Stop = ChatGeneration.MergeStop(null, preset?.Stop),
                Grammar = request.Grammar,
                ReasoningMode = request.ReasoningEffort == "none" ? ReasoningModeEnum.Suppress : ReasoningModeEnum.Split
            };
            ChatGenerationPlan plan = ChatGeneration.Prepare(_Models, engine, modelFile, request.Model, options);
            SharpAI.Models.Ollama.OllamaCompletionOptions sampling = ChatGeneration.BuildSampling(request.TopP, null, null, request.Seed ?? _DefaultSeed, null, null);

            string id = ResponsesIds.New("resp");
            long createdAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

            if (!request.Stream)
            {
                ResponsesOutputBuilder collector = new ResponsesOutputBuilder(null);
                ChatGenerationResult result = await ChatGeneration.RunAsync(engine, plan, statistics, sampling,
                    (delta, cancellation) => collector.AppendAsync(delta, cancellation), token).ConfigureAwait(false);
                JsonObject response = await Complete(collector, result, request, id, createdAt, temperature, statistics, scope, context, token).ConfigureAwait(false);
                return await HttpJson.SendJsonAsync(req, 200, response, token).ConfigureAwait(false);
            }

            req.Http.Response.StatusCode = 200;
            req.Http.Response.ContentType = Constants.EventStreamContentType;
            req.Http.Response.ServerSentEvents = true;
            ResponsesOutputBuilder builder = new ResponsesOutputBuilder((type, data, cancellation) => _Transport.SendEvent(req,
                new ServerSentEvent { Event = type, Data = ResponsesJson.Serialize(data) }, IsTerminal(type), cancellation));
            JsonObject started = ResponsesObjects.Response(id, createdAt, "in_progress", request, temperature, null, null, null, null);
            await builder.EmitAsync("response.created", new JsonObject { ["response"] = started.DeepClone() }, token).ConfigureAwait(false);
            await builder.EmitAsync("response.in_progress", new JsonObject { ["response"] = started }, token).ConfigureAwait(false);

            try
            {
                ChatGenerationResult result = await ChatGeneration.RunAsync(engine, plan, statistics, sampling,
                    (delta, cancellation) => builder.AppendAsync(delta, cancellation), token).ConfigureAwait(false);
                JsonObject response = await Complete(builder, result, request, id, createdAt, temperature, statistics, scope, context, token).ConfigureAwait(false);
                string status = response["status"]?.GetValue<string>() ?? "completed";
                await builder.EmitAsync(status == "incomplete" ? "response.incomplete" : "response.completed", new JsonObject { ["response"] = response }, token).ConfigureAwait(false);
            }
            catch (Exception ex) when (!(ex is OperationCanceledException) || !token.IsCancellationRequested)
            {
                SharpAI.Logging.JsonLog.Warn(_Logging, _Header + "streamed response " + id + " failed: " + ex.Message);
                await Fail(builder, request, id, createdAt, temperature, statistics, ex, token).ConfigureAwait(false);
            }
            return null;
        }

        /// <summary>
        /// <c>GET /v1/responses/{id}</c>.
        /// </summary>
        /// <param name="req">Request; must not be null.</param>
        /// <param name="scope">Caller scope; null is treated as empty.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>Null; the response is written directly.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="req"/> is null.</exception>
        public async Task<object?> RetrieveAsync(ApiRequest req, string? scope, CancellationToken token)
        {
            ArgumentNullException.ThrowIfNull(req);
            string? id = ResponsesRoutes.GetId(req);
            StoredResponse? stored = _Store.Get(scope, id);
            if (stored == null) return await ResponseNotFound(req, id, token).ConfigureAwait(false);
            return await HttpJson.SendJsonAsync(req, 200, stored.Response, token).ConfigureAwait(false);
        }

        /// <summary>
        /// <c>DELETE /v1/responses/{id}</c>.
        /// </summary>
        /// <param name="req">Request; must not be null.</param>
        /// <param name="scope">Caller scope; null is treated as empty.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>Null; the response is written directly.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="req"/> is null.</exception>
        public async Task<object?> DeleteAsync(ApiRequest req, string? scope, CancellationToken token)
        {
            ArgumentNullException.ThrowIfNull(req);
            string? id = ResponsesRoutes.GetId(req);
            if (id == null || !_Store.Delete(scope, id)) return await ResponseNotFound(req, id, token).ConfigureAwait(false);
            return await HttpJson.SendJsonAsync(req, 200, ResponsesObjects.Deleted(id), token).ConfigureAwait(false);
        }

        /// <summary>
        /// <c>GET /v1/responses/{id}/input_items</c> with <c>limit</c> (1 to 100, default 20), <c>order</c> (asc or desc,
        /// default desc), <c>after</c>, and <c>before</c>.
        /// </summary>
        /// <param name="req">Request; must not be null.</param>
        /// <param name="scope">Caller scope; null is treated as empty.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>Null; the response is written directly.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="req"/> is null.</exception>
        /// <exception cref="ArgumentException">Thrown for invalid query values.</exception>
        public async Task<object?> ListInputItemsAsync(ApiRequest req, string? scope, CancellationToken token)
        {
            ArgumentNullException.ThrowIfNull(req);
            string? id = ResponsesRoutes.GetId(req);
            StoredResponse? stored = _Store.Get(scope, id);
            if (stored == null) return await ResponseNotFound(req, id, token).ConfigureAwait(false);

            string? limitText = Query(req, "limit");
            int limit = ResponsesPagination.DefaultLimit;
            if (!String.IsNullOrEmpty(limitText) && !Int32.TryParse(limitText, NumberStyles.Integer, CultureInfo.InvariantCulture, out limit))
                throw new ArgumentException("'limit' must be an integer between 1 and " + ResponsesPagination.MaxLimit + ".");
            ResponsesItemPage page = ResponsesPagination.Page(stored.InputItems, limit, Query(req, "order"), Query(req, "after"), Query(req, "before"));
            return await HttpJson.SendJsonAsync(req, 200, page.ToListObject(), token).ConfigureAwait(false);
        }

        /// <summary>
        /// <c>POST /v1/responses/{id}/cancel</c>. SharpAI has no background mode, so a known response answers 400 and an
        /// unknown one 404, as OpenAI does for responses that were not created in the background.
        /// </summary>
        /// <param name="req">Request; must not be null.</param>
        /// <param name="scope">Caller scope; null is treated as empty.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>Null; the response is written directly.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="req"/> is null.</exception>
        public async Task<object?> CancelAsync(ApiRequest req, string? scope, CancellationToken token)
        {
            ArgumentNullException.ThrowIfNull(req);
            string? id = ResponsesRoutes.GetId(req);
            StoredResponse? stored = _Store.Get(scope, id);
            if (stored == null) return await ResponseNotFound(req, id, token).ConfigureAwait(false);
            return await HttpJson.SendErrorAsync(req, 400, "invalid_request_error", "Only background responses can be cancelled.", null, null, token).ConfigureAwait(false);
        }

        /// <summary>
        /// <c>POST /v1/responses/input_tokens</c>: render the request with the model's chat template (including the tool
        /// instruction) and count its tokens. Loads the model. Media is counted by its placeholder text, not by its
        /// embedding size.
        /// </summary>
        /// <param name="req">Request; must not be null.</param>
        /// <param name="scope">Caller scope for <c>previous_response_id</c>; null is treated as empty.</param>
        /// <param name="files">Resolver for <c>file_id</c> inputs, or null.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>Null; the response is written directly.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="req"/> is null.</exception>
        public async Task<object?> CountInputTokensAsync(ApiRequest req, string? scope, IInputFileResolver? files, CancellationToken token)
        {
            ArgumentNullException.ThrowIfNull(req);
            ResponsesRequest request = ResponsesRequest.Parse(req.Http.Request.DataAsString);
            JsonArray context = new JsonArray();
            if (request.PreviousResponseId != null)
            {
                StoredResponse? previous = _Store.Get(scope, request.PreviousResponseId);
                if (previous == null) return await PreviousNotFound(req, request.PreviousResponseId, token).ConfigureAwait(false);
                context = previous.ConversationItems();
            }
            ModelPreset? preset = _Models.FindPreset(request.Model);
            ModelFile? modelFile = _Models.Find(preset != null ? preset.ModelName : request.Model);
            if (modelFile == null) return await ModelNotFound(req, request.Model, token).ConfigureAwait(false);

            List<ChatMessage> messages = await ResponsesConversation.ToMessagesAsync(Concat(context, request.Input), request.EffectiveInstructions, files, token).ConfigureAwait(false);
            LlamaSharpEngine engine = await _Models.LoadAsync(_Models.GetPath(modelFile), token).ConfigureAwait(false);
            if (preset != null) ChatGeneration.ApplyPresetSystemPrompt(messages, preset.SystemPrompt);
            ChatGenerationPlan plan = ChatGeneration.Render(_Models, engine, modelFile, new ChatGenerationOptions
            {
                Messages = messages,
                Tools = request.Tools,
                ToolsAllowed = request.ToolsAllowed,
                ToolsRequired = request.ToolsRequired,
                RequiredToolName = request.RequiredToolName,
                ReasoningMode = request.ReasoningEffort == "none" ? ReasoningModeEnum.Suppress : ReasoningModeEnum.Split
            });
            int count = engine.CountTokens(plan.Prompt, true, true);
            return await HttpJson.SendJsonAsync(req, 200, new JsonObject { ["object"] = "response.input_tokens", ["input_tokens"] = count }, token).ConfigureAwait(false);
        }

        /// <summary>
        /// <c>POST /v1/responses/compact</c>: summarize the conversation (<c>input</c>, after any
        /// <c>previous_response_id</c> history) with the model and return a <c>compaction</c> item to send as the next
        /// request's input in place of the summarized turns.
        /// </summary>
        /// <param name="req">Request; must not be null.</param>
        /// <param name="scope">Caller scope for <c>previous_response_id</c>; null is treated as empty.</param>
        /// <param name="files">Resolver for <c>file_id</c> inputs, or null.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>Null; the response is written directly.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="req"/> is null.</exception>
        public async Task<object?> CompactAsync(ApiRequest req, string? scope, IInputFileResolver? files, CancellationToken token)
        {
            ArgumentNullException.ThrowIfNull(req);
            ResponsesRequest request = ResponsesRequest.Parse(req.Http.Request.DataAsString);
            JsonArray context = new JsonArray();
            if (request.PreviousResponseId != null)
            {
                StoredResponse? previous = _Store.Get(scope, request.PreviousResponseId);
                if (previous == null) return await PreviousNotFound(req, request.PreviousResponseId, token).ConfigureAwait(false);
                context = previous.ConversationItems();
            }
            JsonArray conversation = Concat(context, request.Input);
            if (conversation.Count == 0) throw new ArgumentException("'input' must contain at least one item to compact.");
            ModelPreset? preset = _Models.FindPreset(request.Model);
            ModelFile? modelFile = _Models.Find(preset != null ? preset.ModelName : request.Model);
            if (modelFile == null) return await ModelNotFound(req, request.Model, token).ConfigureAwait(false);

            string transcript = ResponsesConversation.RenderTranscript(conversation, request.Instructions);
            string enginePath = _Models.GetPath(modelFile);
            bool wasLoaded = _Models.IsLoaded(enginePath);
            LlamaSharpEngine engine = await _Models.LoadAsync(enginePath, token).ConfigureAwait(false);
            InferenceStatistics statistics = new InferenceStatistics(wasLoaded ? 0 : engine.LoadDurationNanoseconds);
            _Transport.Attach(req.Http, statistics);
            List<ChatMessage> messages = new List<ChatMessage>
            {
                new ChatMessage { Role = "system", Content = _CompactionInstruction, Timestamp = DateTime.UtcNow },
                new ChatMessage { Role = "user", Content = "Conversation to summarize:\n\n" + transcript + "\n\nWrite the summary now.", Timestamp = DateTime.UtcNow }
            };
            ChatGenerationPlan plan = ChatGeneration.Prepare(_Models, engine, modelFile, request.Model, new ChatGenerationOptions
            {
                Messages = messages,
                MaxTokens = _CompactionMaxTokens,
                FitMaxTokensToContext = true,
                Temperature = 0.2f,
                ReasoningMode = ReasoningModeEnum.Suppress
            });
            ChatGenerationResult result = await ChatGeneration.RunAsync(engine, plan, statistics, null, null, token).ConfigureAwait(false);

            JsonObject compaction = new JsonObject
            {
                ["id"] = ResponsesIds.New("cmp"),
                ["type"] = "compaction",
                ["encrypted_content"] = ResponsesConversation.EncodeCompaction(result.Content)
            };
            JsonObject body = new JsonObject
            {
                ["id"] = ResponsesIds.New("cmp"),
                ["object"] = "response.compaction",
                ["created_at"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                ["model"] = request.Model,
                ["output"] = new JsonArray { compaction },
                ["usage"] = ResponsesObjects.Usage(statistics.PromptTokens, statistics.CompletionTokens, 0)
            };
            return await HttpJson.SendJsonAsync(req, 200, body, token).ConfigureAwait(false);
        }

        #endregion

        #region Private-Methods

        private static bool IsTerminal(string type)
        {
            return type == "response.completed" || type == "response.incomplete" || type == "response.failed";
        }

        private static JsonArray Concat(JsonArray first, JsonArray second)
        {
            JsonArray result = new JsonArray();
            foreach (JsonNode? item in first) result.Add(item?.DeepClone());
            foreach (JsonNode? item in second) result.Add(item?.DeepClone());
            return result;
        }

        private static string? Query(ApiRequest req, string name)
        {
            string? value = req.Http.Request.Query.Elements?[name];
            return String.IsNullOrEmpty(value) ? null : value;
        }

        private async Task<JsonObject> Complete(ResponsesOutputBuilder builder, ChatGenerationResult result, ResponsesRequest request, string id, long createdAt,
            float temperature, InferenceStatistics statistics, string? scope, JsonArray context, CancellationToken token)
        {
            bool incomplete = result.ReachedTokenLimit && result.ToolCalls.Count == 0;
            JsonArray output = await builder.FinishAsync(result.ToolCalls, incomplete, token).ConfigureAwait(false);
            JsonObject usage = ResponsesObjects.Usage(statistics.PromptTokens, statistics.CompletionTokens, result.ReasoningTokens);
            JsonObject response = ResponsesObjects.Response(id, createdAt, incomplete ? "incomplete" : "completed", request, temperature,
                (JsonArray)output.DeepClone(), usage, incomplete ? "max_output_tokens" : null, null);
            if (request.Store)
            {
                _Store.Put(new StoredResponse
                {
                    Id = id,
                    Scope = scope ?? String.Empty,
                    Response = response,
                    InputItems = request.Input,
                    ContextItems = context
                });
            }
            return response;
        }

        private async Task Fail(ResponsesOutputBuilder builder, ResponsesRequest request, string id, long createdAt, float temperature,
            InferenceStatistics statistics, Exception error, CancellationToken token)
        {
            string code = error is SharpAI.Exceptions.ContextLimitException ? "context_length_exceeded"
                : error is ArgumentException || error is FormatException || error is NotSupportedException ? "invalid_request_error"
                : "server_error";
            JsonObject failure = new JsonObject { ["code"] = code, ["message"] = error.Message };
            try
            {
                await builder.EmitAsync("error", new JsonObject { ["code"] = code, ["message"] = error.Message, ["param"] = null }, token).ConfigureAwait(false);
                JsonObject response = ResponsesObjects.Response(id, createdAt, "failed", request, temperature, (JsonArray)builder.Output.DeepClone(),
                    ResponsesObjects.Usage(statistics.PromptTokens, statistics.CompletionTokens, 0), null, failure);
                await builder.EmitAsync("response.failed", new JsonObject { ["response"] = response }, token).ConfigureAwait(false);
            }
            catch (Exception sendError) when (sendError is System.IO.IOException || sendError is OperationCanceledException || sendError is ObjectDisposedException || sendError is InvalidOperationException)
            {
                SharpAI.Logging.JsonLog.Debug(_Logging, _Header + "could not report failure of " + id + ": " + sendError.Message);
            }
        }

        private static Task<object?> ResponseNotFound(ApiRequest req, string? id, CancellationToken token)
        {
            return HttpJson.SendErrorAsync(req, 404, "invalid_request_error", "Response with id '" + (id ?? String.Empty) + "' not found.", null, null, token);
        }

        private static Task<object?> PreviousNotFound(ApiRequest req, string id, CancellationToken token)
        {
            return HttpJson.SendErrorAsync(req, 404, "invalid_request_error", "Previous response with id '" + id + "' not found.", "previous_response_id", "previous_response_not_found", token);
        }

        private static Task<object?> ModelNotFound(ApiRequest req, string model, CancellationToken token)
        {
            return HttpJson.SendErrorAsync(req, 404, "invalid_request_error", "The model `" + model + "` does not exist or you do not have access to it.", "model", "model_not_found", token);
        }

        #endregion
    }
}
