namespace SharpAI.Http
{
    using System;
    using System.Collections.Concurrent;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using System.Threading.Channels;
    using SharpAI.Engines;
    using SharpAI.Grammars;
    using SharpAI.Helpers;
    using SharpAI.Hosting;
    using SharpAI.Models;
    using SharpAI.Models.Ollama;
    using SharpAI.Operations;
    using SharpAI.Prompts;
    using SharpAI.Serialization;
    using SharpAI.Tools;
    using SyslogLogging;
    using WatsonWebserver.Core;
    using Constants = SharpAI.Constants;

    /// <summary>Shared Ollama inference behavior. Host policy owns model access; request state remains local.</summary>
    public sealed class OllamaInferenceHandler
    {
        private readonly IInferenceModels _Models;
        private readonly InferenceTransport _Transport;
        private readonly LoggingModule _Logging;
        private readonly Serializer _Serializer;
        private readonly string _Header = "[Inference] ";
        private const string _TimestampFormat = "yyyy-MM-ddTHH:mm:ss.ffffffZ";
        /// <summary>Create a shared inference handler. Dependencies are host-owned and must not be null.</summary>
        public OllamaInferenceHandler(IInferenceModels models, InferenceTransport transport, LoggingModule logging, Serializer serializer)
        {
            _Models = models ?? throw new ArgumentNullException(nameof(models));
            _Transport = transport ?? throw new ArgumentNullException(nameof(transport));
            _Logging = logging ?? throw new ArgumentNullException(nameof(logging));
            _Serializer = serializer ?? throw new ArgumentNullException(nameof(serializer));
        }

        /// <summary>Execute the compatible inference request. Returns null after streaming, otherwise a response object.</summary>
        public async Task<object?> GenerateEmbeddings(
            ApiRequest req,
            OllamaGenerateEmbeddingsRequest ger,
            CancellationToken token = default)
        {
            ArgumentNullException.ThrowIfNull(req);
            ArgumentNullException.ThrowIfNull(ger);
            using System.Diagnostics.Activity requestSpan = SharpAI.Telemetry.SharpAITelemetry.StartInference("embedding", ger.Model);

            if (String.IsNullOrEmpty(ger.Model)) throw new ArgumentException("A model name is required.", nameof(ger.Model));

            req.Http.Response.ContentType = Constants.JsonContentType;

            OllamaGenerateEmbeddingsResult ret = new OllamaGenerateEmbeddingsResult
            {
                Model = ger.Model
            };

            ModelFile? modelFile = _Models.Find(ger.Model);
            if (modelFile == null)
            {
                SharpAI.Logging.JsonLog.Warn(_Logging, _Header + "model " + ger.Model + " not found");

                req.Http.Response.StatusCode = 404;

                return new
                {
                    error = $"model '{ger.Model}' not found, try pulling it first"
                };
            }

            LlamaSharpEngine engine = await _Models.LoadAsync(_Models.GetPath(modelFile), token).ConfigureAwait(false);

            if (!engine.SupportsEmbeddings)
            {
                SharpAI.Logging.JsonLog.Warn(_Logging, _Header + "model '" + ger.Model + "' does not support embeddings");

                req.Http.Response.StatusCode = 500;

                return new
                {
                    error = $"model '{ger.Model}' does not support embeddings"
                };
            }

            if (ger.IsSingleInput())
            {
                string input = ger.GetInput();

                if (!String.IsNullOrEmpty(input))
                {
                    float[][] embeddings = new float[1][];

                    ret.Embeddings = new float[1][];

                    if (!String.IsNullOrEmpty(input))
                    {
                        embeddings[0] = await engine.GenerateEmbeddingsAsync(input, token).ConfigureAwait(false);
                        ret.Embeddings = embeddings;
                    }
                }
            }
            else
            {
                string[] inputs = ger.GetInputs();

                if (inputs.Length > 0)
                {
                    foreach (string input in inputs)
                    {
                        if (String.IsNullOrEmpty(input))
                        {
                            SharpAI.Logging.JsonLog.Warn(_Logging, _Header + "input contains null or invalid entries");

                            req.Http.Response.StatusCode = 400;

                            return new
                            {
                                error = $"invalid input type"
                            };
                        }
                    }

                    ret.Embeddings = await engine.GenerateEmbeddingsAsync(inputs.ToArray(), token).ConfigureAwait(false);
                }
            }

            if (ger.Dimensions.HasValue && ret.Embeddings is float[][] vectors)
            {
                for (int i = 0; i < vectors.Length; i++)
                {
                    if (vectors[i] == null) continue;
                    if (ger.Dimensions.Value > vectors[i].Length)
                        throw new ArgumentException("dimensions must be at most " + vectors[i].Length + " for this model.");
                    vectors[i] = EmbeddingFormatter.Truncate(vectors[i], ger.Dimensions.Value);
                }
                ret.Embeddings = vectors;
            }

            return ret;
        }


        /// <summary>Execute the compatible inference request. Returns null after streaming, otherwise a response object.</summary>
        public async Task<object?> GenerateCompletion(
            ApiRequest req,
            OllamaGenerateCompletionRequest gcr,
            CancellationToken token = default)
        {
            ArgumentNullException.ThrowIfNull(req);
            ArgumentNullException.ThrowIfNull(gcr);
            using System.Diagnostics.Activity requestSpan = SharpAI.Telemetry.SharpAITelemetry.StartInference("completion", gcr.Model);

            if (String.IsNullOrEmpty(gcr.Model)) throw new ArgumentException("A model name is required.", nameof(gcr.Model));

            req.Http.Response.ContentType = Constants.JsonContentType;

            ModelFile? modelFile = _Models.Find(gcr.Model);
            if (modelFile == null)
            {
                SharpAI.Logging.JsonLog.Warn(_Logging, _Header + "model " + gcr.Model + " not found");

                req.Http.Response.StatusCode = 404;

                return new
                {
                    error = $"model '{gcr.Model}' not found"
                };
            }

            List<MediaInput> media = ParseImages(gcr.Images);

            string enginePath = _Models.GetPath(modelFile);
            bool wasLoaded = _Models.IsLoaded(enginePath);
            LlamaSharpEngine engine = await _Models.LoadAsync(enginePath, token).ConfigureAwait(false);
            InferenceStatistics statistics = new InferenceStatistics(wasLoaded ? 0 : engine.LoadDurationNanoseconds);
            _Transport.Attach(req.Http, statistics);

            if (!engine.SupportsGeneration)
            {
                SharpAI.Logging.JsonLog.Warn(_Logging, _Header + "'" + gcr.Model + "' does not support generate");

                req.Http.Response.StatusCode = 400;

                return new
                {
                    error = $"model '{gcr.Model}' does not support generate"
                };
            }

            MediaSupport.Validate(engine, media, gcr.Model);
            int maxTokens = gcr.Options.NumPredict ?? 128;
            float temperature = gcr.Options.Temperature ?? 0.6f;
            ReasoningModeEnum reasoningMode = ResolveReasoningMode(gcr.Think, gcr.Options.DisplayThinking);
            string[]? stopSequences = gcr.Options.Stop?.ToArray();
            string prompt = gcr.Prompt ?? String.Empty;

            // Ollama formats the prompt (and system) with the model's chat template unless raw is true. A suffix
            // asks for fill-in-the-middle, which uses the model's FIM tokens instead of the chat template.
            if (!String.IsNullOrEmpty(prompt))
            {
                if (!String.IsNullOrEmpty(gcr.Suffix))
                {
                    if (media.Count > 0) throw new ArgumentException("images cannot be combined with suffix.");
                    prompt = engine.BuildFillInMiddlePrompt(prompt, gcr.Suffix);
                }
                else if (gcr.Raw == true)
                {
                    if (media.Count > 0) throw new ArgumentException("images cannot be combined with raw; the prompt must be templated to place the images.");
                }
                else
                {
                    List<ChatMessage> messages = new List<ChatMessage>();
                    if (!String.IsNullOrEmpty(gcr.System)) messages.Add(new ChatMessage { Role = "system", Content = gcr.System, Timestamp = DateTime.UtcNow });
                    messages.Add(new ChatMessage { Role = "user", Content = prompt, Media = media.Count > 0 ? media : null, Timestamp = DateTime.UtcNow });
                    ChatTemplateResult templated = _Models.FormatChat(engine, modelFile, messages);
                    prompt = PrepareReasoningPrompt(templated.Prompt, reasoningMode, engine);
                    if (stopSequences == null || stopSequences.Length == 0) stopSequences = templated.StopSequences;
                }

                if (stopSequences == null || stopSequences.Length == 0)
                    stopSequences = ChatFormatHelper.GetDefaultStopSequences(ChatFormatHelper.ModelFamilyToChatFormat(modelFile.Family, ChatFormatEnum.Simple));
                engine.ValidateContext(prompt, media, maxTokens);
            }

            bool startInside = ReasoningSplitter.PromptOpensReasoning(prompt);
            string? jsonGrammar = JsonGrammar.ForOllamaFormat(gcr.Format);
            SharpAI.Models.Ollama.OllamaCompletionOptions sampling = gcr.Options;

            if (gcr.Stream == false)
            {
                ChatStreamProcessor processor = new ChatStreamProcessor(reasoningMode, startInside, false);
                if (!String.IsNullOrEmpty(prompt))
                {
                    await foreach (string curr in GenerateAsync(engine, prompt, media, maxTokens, temperature, stopSequences, jsonGrammar, token, statistics, sampling).ConfigureAwait(false))
                        processor.Process(curr);
                }
                processor.Finish();

                Dictionary<string, object> done = DoneRecord(gcr.Model, statistics, DoneReason(statistics, maxTokens, false));
                done["response"] = processor.Content;
                if (processor.Reasoning.Length > 0) done["thinking"] = processor.Reasoning;
                return done;
            }

            req.Http.Response.ContentType = Constants.NdJsonContentType;
            req.Http.Response.ChunkedTransfer = true;

            ChatStreamProcessor streamProcessor = new ChatStreamProcessor(reasoningMode, startInside, false);
            if (!String.IsNullOrEmpty(prompt))
            {
                await foreach (string curr in GenerateAsync(engine, prompt, media, maxTokens, temperature, stopSequences, jsonGrammar, token, statistics, sampling).ConfigureAwait(false))
                {
                    ChatDelta delta = streamProcessor.Process(curr);
                    if (delta.IsEmpty) continue;
                    await SendLine(req, GenerateChunk(gcr.Model, delta), false, token).ConfigureAwait(false);
                }
            }

            ChatDelta last = streamProcessor.Finish();
            if (!last.IsEmpty) await SendLine(req, GenerateChunk(gcr.Model, last), false, token).ConfigureAwait(false);

            Dictionary<string, object> final = DoneRecord(gcr.Model, statistics, DoneReason(statistics, maxTokens, false));
            final["response"] = "";
            await SendLine(req, final, true, token).ConfigureAwait(false);
            return null;
        }

        /// <summary>Execute the compatible inference request. Returns null after streaming, otherwise a response object.</summary>
        public async Task<object?> GenerateChatCompletion(
            ApiRequest req,
            OllamaGenerateChatCompletionRequest gcr,
            CancellationToken token = default)
        {
            ArgumentNullException.ThrowIfNull(req);
            ArgumentNullException.ThrowIfNull(gcr);
            using System.Diagnostics.Activity requestSpan = SharpAI.Telemetry.SharpAITelemetry.StartInference("chat", gcr.Model);

            if (String.IsNullOrEmpty(gcr.Model)) throw new ArgumentException("A model name is required.", nameof(gcr.Model));
            if (gcr.Messages == null) gcr.Messages = new List<OllamaChatMessage>();

            req.Http.Response.ContentType = Constants.JsonContentType;

            // Modelfile-equivalent presets (W5.T4): resolve a preset by the requested model name and run its
            // base model with the preset's defaults applied below.
            ModelPreset? preset = _Models.FindPreset(gcr.Model);
            string effectiveModel = preset != null ? preset.ModelName : gcr.Model;

            ModelFile? modelFile = _Models.Find(effectiveModel);
            if (modelFile == null)
            {
                SharpAI.Logging.JsonLog.Warn(_Logging, _Header + "model " + effectiveModel + " not found");

                req.Http.Response.StatusCode = 404;

                return new
                {
                    error = $"model '{gcr.Model}' not found"
                };
            }

            // Parse every message before loading the model so malformed images or tool calls fail fast with a 400.
            List<ChatMessage> messages = BuildChatMessages(gcr.Messages);
            List<MediaInput> media = new List<MediaInput>();
            foreach (ChatMessage message in messages)
            {
                if (message.Media != null) media.AddRange(message.Media);
            }

            string enginePath = _Models.GetPath(modelFile);
            bool wasLoaded = _Models.IsLoaded(enginePath);
            LlamaSharpEngine engine = await _Models.LoadAsync(enginePath, token).ConfigureAwait(false);
            InferenceStatistics statistics = new InferenceStatistics(wasLoaded ? 0 : engine.LoadDurationNanoseconds);
            _Transport.Attach(req.Http, statistics);

            if (!engine.SupportsGeneration)
            {
                SharpAI.Logging.JsonLog.Warn(_Logging, _Header + "'" + effectiveModel + "' does not support generate");

                req.Http.Response.StatusCode = 400;

                return new
                {
                    error = $"model '{gcr.Model}' does not support generate"
                };
            }

            MediaSupport.Validate(engine, media, gcr.Model);

            // Apply a preset system prompt when the request carries no system message.
            if (preset != null && !String.IsNullOrEmpty(preset.SystemPrompt))
            {
                bool hasSystem = false;
                for (int i = 0; i < messages.Count; i++)
                {
                    if (String.Equals(messages[i].Role, "system", StringComparison.OrdinalIgnoreCase)) { hasSystem = true; break; }
                }
                if (!hasSystem) messages.Insert(0, new ChatMessage { Role = "system", Content = preset.SystemPrompt, Timestamp = DateTime.UtcNow });
            }

            // Tool/function calling (W4.T1): inject a tool-description system instruction when tools are
            // supplied, then parse the model output back into tool_calls below.
            List<ToolDefinition> toolDefinitions = ToolRequestMapper.FromOllama(gcr.Tools);
            bool toolsRequested = toolDefinitions.Count > 0;
            if (toolsRequested)
            {
                string toolInstruction = ToolPromptBuilder.BuildSystemInstruction(toolDefinitions);
                if (!String.IsNullOrEmpty(toolInstruction))
                {
                    bool merged = false;
                    for (int i = 0; i < messages.Count; i++)
                    {
                        if (String.Equals(messages[i].Role, "system", StringComparison.OrdinalIgnoreCase))
                        {
                            messages[i].Content = (messages[i].Content ?? String.Empty).TrimEnd() + "\n\n" + toolInstruction;
                            merged = true;
                            break;
                        }
                    }
                    if (!merged) messages.Insert(0, new ChatMessage { Role = "system", Content = toolInstruction, Timestamp = DateTime.UtcNow });
                }
            }

            ReasoningModeEnum reasoningMode = ResolveReasoningMode(gcr.Think, gcr.Options.DisplayThinking);

            // Prefer the model's embedded GGUF chat template; fall back to the family template.
            ChatTemplateResult templateResult = _Models.FormatChat(engine, modelFile, messages);
            string prompt = messages.Count > 0 ? PrepareReasoningPrompt(templateResult.Prompt, reasoningMode, engine) : String.Empty;
            bool startInside = ReasoningSplitter.PromptOpensReasoning(prompt);

            // Use client-provided stop sequences, or those the resolver derived (empty for embedded
            // templates, which rely on the model's native end-of-turn tokens).
            string[]? stopSequences = gcr.Options.Stop?.ToArray();
            if (stopSequences == null || stopSequences.Length == 0)
                stopSequences = templateResult.StopSequences;

            // Preset param fallbacks (W5.T4): request options win; otherwise the preset supplies defaults.
            if (preset != null)
            {
                if (gcr.Options.NumPredict == null && preset.MaxTokens.HasValue) gcr.Options.NumPredict = preset.MaxTokens.Value;
                if (gcr.Options.Temperature == null && preset.Temperature.HasValue) gcr.Options.Temperature = preset.Temperature.Value;
                if (preset.Stop != null && preset.Stop.Count > 0)
                {
                    List<string> mergedStop = new List<string>(stopSequences ?? Array.Empty<string>());
                    foreach (string s in preset.Stop)
                        if (!String.IsNullOrEmpty(s) && !mergedStop.Contains(s)) mergedStop.Add(s);
                    stopSequences = mergedStop.ToArray();
                }
            }

            int maxTokens = gcr.Options.NumPredict ?? 128;
            float temperature = gcr.Options.Temperature ?? 0.6f;
            if (!String.IsNullOrEmpty(prompt)) engine.ValidateContext(prompt, media, maxTokens);

            // JSON mode (W4.T4): honor the Ollama `format` field via a JSON GBNF grammar, unless tools are in
            // play (tool output is not plain JSON).
            string? jsonGrammar = toolsRequested ? null : JsonGrammar.ForOllamaFormat(gcr.Format);

            ChatStreamProcessor processor = new ChatStreamProcessor(reasoningMode, startInside, toolsRequested);

            if (gcr.Stream == false)
            {
                if (!String.IsNullOrEmpty(prompt))
                {
                    await foreach (string curr in GenerateAsync(engine, prompt, media, maxTokens, temperature, stopSequences, jsonGrammar, token, statistics, gcr.Options).ConfigureAwait(false))
                        processor.Process(curr);
                }
                processor.Finish();

                bool calledTools = processor.ToolCalls.Count > 0;
                Dictionary<string, object> done = DoneRecord(gcr.Model, statistics, DoneReason(statistics, maxTokens, calledTools));
                done["message"] = ChatMessageRecord(calledTools ? "" : processor.Content, processor.Reasoning,
                    calledTools ? ToolResponseMapper.ToOllama(processor.ToolCalls) : null);
                return done;
            }

            req.Http.Response.ContentType = Constants.NdJsonContentType;
            req.Http.Response.ChunkedTransfer = true;

            if (!String.IsNullOrEmpty(prompt))
            {
                await foreach (string curr in GenerateAsync(engine, prompt, media, maxTokens, temperature, stopSequences, jsonGrammar, token, statistics, gcr.Options).ConfigureAwait(false))
                {
                    ChatDelta delta = processor.Process(curr);
                    if (delta.IsEmpty) continue;
                    await SendLine(req, ChatChunk(gcr.Model, ChatMessageRecord(delta.Content, delta.Reasoning, null)), false, token).ConfigureAwait(false);
                }
            }

            ChatDelta last = processor.Finish();
            if (!last.IsEmpty) await SendLine(req, ChatChunk(gcr.Model, ChatMessageRecord(last.Content, last.Reasoning, null)), false, token).ConfigureAwait(false);

            bool streamedTools = processor.ToolCalls.Count > 0;
            if (streamedTools)
                await SendLine(req, ChatChunk(gcr.Model, ChatMessageRecord("", "", ToolResponseMapper.ToOllama(processor.ToolCalls))), false, token).ConfigureAwait(false);

            Dictionary<string, object> final = DoneRecord(gcr.Model, statistics, DoneReason(statistics, maxTokens, streamedTools));
            final["message"] = ChatMessageRecord("", "", null);
            await SendLine(req, final, true, token).ConfigureAwait(false);
            return null;
        }

        private static IAsyncEnumerable<string> GenerateAsync(LlamaSharpEngine engine, string prompt, List<MediaInput> media, int maxTokens, float temperature,
            string[]? stopSequences, string? grammar, CancellationToken token, InferenceStatistics statistics, OllamaCompletionOptions sampling)
        {
            return engine.GenerateChatCompletionStreamAsync(prompt, media, maxTokens, temperature, stopSequences, grammar, token, statistics, sampling);
        }

        // Convert Ollama messages to prompt messages: images become media, assistant tool calls are replayed in the
        // <tool_call> format, and tool results become <tool_response> user turns named by tool_name. Earlier
        // thinking is not replayed, matching how chat templates drop past reasoning.
        private static List<ChatMessage> BuildChatMessages(List<OllamaChatMessage> source)
        {
            List<ChatMessage> messages = new List<ChatMessage>();
            foreach (OllamaChatMessage msg in source)
            {
                if (msg == null) continue;
                string role = String.IsNullOrEmpty(msg.Role) ? "user" : msg.Role;
                if (role == "tool")
                {
                    ToolHistoryRenderer.AddResult(messages, msg.ToolName, msg.Content);
                    continue;
                }

                string content = msg.Content ?? String.Empty;
                if (role == "assistant" && msg.ToolCalls != null && msg.ToolCalls.Count > 0)
                {
                    List<ParsedToolCall> calls = new List<ParsedToolCall>();
                    foreach (OllamaToolCall call in msg.ToolCalls)
                    {
                        if (call?.Function == null || String.IsNullOrEmpty(call.Function.Name)) continue;
                        calls.Add(new ParsedToolCall { Name = call.Function.Name, ArgumentsJson = call.Function.Arguments });
                    }
                    content = ToolHistoryRenderer.RenderAssistant(content, calls);
                }

                List<MediaInput> images = ParseImages(msg.Images);
                messages.Add(new ChatMessage { Role = role, Content = content, Media = images.Count > 0 ? images : null, Timestamp = DateTime.UtcNow });
            }
            return messages;
        }

        // Ollama images are raw base64 strings (a data: URL is accepted too).
        private static List<MediaInput> ParseImages(List<string>? images)
        {
            List<MediaInput> media = new List<MediaInput>();
            if (images == null) return media;
            for (int i = 0; i < images.Count; i++)
            {
                if (String.IsNullOrWhiteSpace(images[i])) throw new ArgumentException("images[" + i + "] is empty.");
                media.Add(MediaInput.FromBase64(images[i]));
            }
            return media;
        }

        // think: false suppresses reasoning; true or a level returns it in `thinking`. Without think, the legacy
        // display_thinking option keeps reasoning inline; otherwise reasoning is returned in `thinking`.
        private static ReasoningModeEnum ResolveReasoningMode(string? think, bool? displayThinking)
        {
            if (think == "false") return ReasoningModeEnum.Suppress;
            if (think == null && displayThinking == true) return ReasoningModeEnum.Raw;
            return ReasoningModeEnum.Split;
        }

        private static string PrepareReasoningPrompt(string prompt, ReasoningModeEnum mode, LlamaSharpEngine engine)
        {
            if (mode == ReasoningModeEnum.Suppress) return ReasoningSplitter.SuppressReasoning(prompt, engine.UsesThinkingTags);
            return prompt;
        }

        private static string DoneReason(InferenceStatistics statistics, int maxTokens, bool calledTools)
        {
            if (calledTools) return "tool_calls";
            return statistics.CompletionTokens >= maxTokens ? "length" : "stop";
        }

        private static Dictionary<string, object> ChatMessageRecord(string content, string reasoning, List<OllamaToolCall>? toolCalls)
        {
            Dictionary<string, object> message = new Dictionary<string, object>
            {
                { "role", "assistant" },
                { "content", content ?? String.Empty }
            };
            if (!String.IsNullOrEmpty(reasoning)) message["thinking"] = reasoning;
            if (toolCalls != null && toolCalls.Count > 0) message["tool_calls"] = toolCalls;
            return message;
        }

        private static Dictionary<string, object> ChatChunk(string model, Dictionary<string, object> message)
        {
            return new Dictionary<string, object>
            {
                { "model", model },
                { "created_at", DateTime.UtcNow.ToString(_TimestampFormat) },
                { "message", message },
                { "done", false }
            };
        }

        private static Dictionary<string, object> GenerateChunk(string model, ChatDelta delta)
        {
            Dictionary<string, object> chunk = new Dictionary<string, object>
            {
                { "model", model },
                { "created_at", DateTime.UtcNow.ToString(_TimestampFormat) },
                { "response", delta.Content },
                { "done", false }
            };
            if (delta.Reasoning.Length > 0) chunk["thinking"] = delta.Reasoning;
            return chunk;
        }

        private static Dictionary<string, object> DoneRecord(string model, InferenceStatistics statistics, string doneReason)
        {
            return new Dictionary<string, object>
            {
                { "model", model },
                { "created_at", DateTime.UtcNow.ToString(_TimestampFormat) },
                { "done", true },
                { "done_reason", doneReason },
                { "total_duration", statistics.TotalDurationNanoseconds },
                { "first_token_duration", statistics.FirstTokenDurationNanoseconds },
                { "queue_duration", statistics.QueueDurationNanoseconds },
                { "phase_timings_approximate", statistics.PhaseTimingsApproximate },
                { "cancelled", statistics.Cancelled },
                { "load_duration", statistics.LoadDurationNanoseconds },
                { "prompt_eval_count", statistics.PromptTokens },
                { "prompt_eval_duration", statistics.PromptDurationNanoseconds },
                { "eval_count", statistics.CompletionTokens },
                { "eval_duration", statistics.GenerationDurationNanoseconds }
            };
        }

        private async Task SendLine(ApiRequest req, object record, bool isFinal, CancellationToken token)
        {
            string json = _Serializer.SerializeJson(record, false) + Environment.NewLine;
            await _Transport.SendChunk(req, Encoding.UTF8.GetBytes(json), isFinal, token).ConfigureAwait(false);
        }

    }
}
