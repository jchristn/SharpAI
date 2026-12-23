namespace SharpAI.Http
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.IO;
    using System.Linq;
    using System.Text;
    using System.Text.Json;
    using System.Threading;
    using System.Threading.Tasks;
    using SharpAI.Engines;
    using SharpAI.Grammars;
    using SharpAI.Helpers;
    using SharpAI.Hosting;
    using SharpAI.Models;
    using SharpAI.Models.OpenAI;
    using SharpAI.Operations;
    using SharpAI.Prompts;
    using SharpAI.Serialization;
    using SharpAI.Telemetry;
    using SharpAI.Tools;
    using SyslogLogging;
    using WatsonWebserver.Core;
    using Constants = SharpAI.Constants;

    /// <summary>Shared OpenAI inference behavior. Host policy owns model access; request state remains local.</summary>
    public sealed class OpenAIInferenceHandler
    {
        private readonly IInferenceModels _Models;
        private readonly InferenceTransport _Transport;
        private readonly LoggingModule _Logging;
        private readonly Serializer _Serializer;
        private readonly string _Header = "[Inference] ";
        private const int _MaxChoices = 16;
        /// <summary>Create a shared inference handler. Dependencies are host-owned and must not be null.</summary>
        public OpenAIInferenceHandler(IInferenceModels models, InferenceTransport transport, LoggingModule logging, Serializer serializer)
        {
            _Models = models ?? throw new ArgumentNullException(nameof(models));
            _Transport = transport ?? throw new ArgumentNullException(nameof(transport));
            _Logging = logging ?? throw new ArgumentNullException(nameof(logging));
            _Serializer = serializer ?? throw new ArgumentNullException(nameof(serializer));
        }

        /// <summary>Execute the compatible inference request. Returns null after streaming, otherwise a response object.</summary>
        public async Task<object?> GenerateEmbeddings(
            ApiRequest req,
            OpenAIGenerateEmbeddingsRequest ger,
            CancellationToken token = default)
        {
            ArgumentNullException.ThrowIfNull(req);
            using Activity requestSpan = SharpAITelemetry.StartInference("embedding", ger?.Model);

            ArgumentNullException.ThrowIfNull(ger);
            if (String.IsNullOrEmpty(ger.Model))
            {
                req.Http.Response.StatusCode = 400;

                return new OpenAIError
                {
                    Error = new OpenAIErrorDetails
                    {
                        Message = "you must provide a model parameter",
                        Type = "invalid_request_error",
                        Parameters = null,
                        Code = null
                    }
                };
            }

            if (ger.Input == null)
            {
                SharpAI.Logging.JsonLog.Warn(_Logging, _Header + "no input supplied in embeddings request");

                req.Http.Response.StatusCode = 400;

                return new OpenAIError
                {
                    Error = new OpenAIErrorDetails
                    {
                        Message = "'input' is a required property",
                        Type = "invalid_request_error",
                        Parameters = null,
                        Code = null
                    }
                };
            }

            string encodingFormat = String.IsNullOrEmpty(ger.EncodingFormat) ? "float" : ger.EncodingFormat;
            if (encodingFormat != "float" && encodingFormat != "base64")
                return InvalidRequest(req, "encoding_format must be 'float' or 'base64'.", "encoding_format");
            bool base64 = encodingFormat == "base64";

            req.Http.Response.ContentType = Constants.JsonContentType;

            OpenAIGenerateEmbeddingsResult ret = new OpenAIGenerateEmbeddingsResult
            {
                Model = ger.Model,
                Object = "list",
                Data = new List<OpenAIEmbedding>()
            };

            ModelFile? modelFile = _Models.Find(ger.Model);
            if (modelFile == null)
            {
                SharpAI.Logging.JsonLog.Warn(_Logging, _Header + "model " + ger.Model + " not found");

                req.Http.Response.StatusCode = 404;

                return new OpenAIError
                {
                    Error = new OpenAIErrorDetails
                    {
                        Message = "The model `" + ger.Model + "` does not exist or you do not have access to it.",
                        Type = "invalid_request_error",
                        Parameters = null,
                        Code = "model_not_found"
                    }
                };
            }

            LlamaSharpEngine engine = await _Models.LoadAsync(_Models.GetPath(modelFile), token).ConfigureAwait(false);

            if (!engine.SupportsEmbeddings)
            {
                SharpAI.Logging.JsonLog.Warn(_Logging, _Header + "model '" + ger.Model + "' does not support embeddings");

                req.Http.Response.StatusCode = 403;

                return new OpenAIError
                {
                    Error = new OpenAIErrorDetails
                    {
                        Message = "You are not allowed to generate embeddings from this model",
                        Type = "invalid_request_error",
                        Parameters = null,
                        Code = null
                    }
                };
            }

            if (ger.IsSingleInput())
            {
                string input = ger.GetInput();

                if (String.IsNullOrEmpty(input))
                {
                    SharpAI.Logging.JsonLog.Warn(_Logging, _Header + "no input supplied in embeddings request");

                    req.Http.Response.StatusCode = 400;

                    return new OpenAIError
                    {
                        Error = new OpenAIErrorDetails
                        {
                            Message = "'input' is a required property",
                            Type = "invalid_request_error",
                            Parameters = null,
                            Code = null
                        }
                    };
                }
                else
                {
                    float[] vector = await engine.GenerateEmbeddingsAsync(input, token).ConfigureAwait(false);
                    ret.Data.Add(new OpenAIEmbedding
                    {
                        Object = "embedding",
                        Index = 0,
                        Embedding = ShapeEmbedding(vector, ger.Dimensions)
                    });
                }
            }
            else
            {
                string[] inputs = ger.GetInputs();

                if (inputs == null || inputs.Length < 1)
                {
                    SharpAI.Logging.JsonLog.Warn(_Logging, _Header + "null or empty inputs supplied in embeddings request");

                    req.Http.Response.StatusCode = 400;

                    return new OpenAIError
                    {
                        Error = new OpenAIErrorDetails
                        {
                            Message = "'$.input' is invalid. Please check the API reference: https://platform.openai.com/docs/api-reference.",
                            Type = "invalid_request_error",
                            Parameters = null,
                            Code = null
                        }
                    };
                }

                for (int i = 0; i < inputs.Length; i++)
                {
                    if (String.IsNullOrEmpty(inputs[i]))
                    {
                        SharpAI.Logging.JsonLog.Warn(_Logging, _Header + "inputs contains null or invalid entries");

                        req.Http.Response.StatusCode = 400;

                        return new OpenAIError
                        {
                            Error = new OpenAIErrorDetails
                            {
                                Message = "'$.input' is invalid. Please check the API reference: https://platform.openai.com/docs/api-reference.",
                                Type = "invalid_request_error",
                                Parameters = null,
                                Code = null
                            }
                        };
                    }
                }

                for (int i = 0; i < inputs.Length; i++)
                {
                    float[] vector = await engine.GenerateEmbeddingsAsync(inputs[i], token).ConfigureAwait(false);
                    ret.Data.Add(new OpenAIEmbedding
                    {
                        Object = "embedding",
                        Index = i,
                        Embedding = ShapeEmbedding(vector, ger.Dimensions)
                    });
                }
            }

            if (base64)
            {
                List<object> encoded = new List<object>();
                foreach (OpenAIEmbedding item in ret.Data)
                    encoded.Add(new { @object = item.Object, index = item.Index, embedding = EmbeddingFormatter.ToBase64(item.Embedding) });
                return new { @object = ret.Object, data = encoded, model = ret.Model, usage = ret.Usage };
            }

            return ret;
        }

        // Shorten to the requested dimensions (renormalized) when asked; otherwise return the vector unchanged.
        private static float[] ShapeEmbedding(float[] vector, int? dimensions)
        {
            if (!dimensions.HasValue || dimensions.Value == vector.Length) return vector;
            if (dimensions.Value > vector.Length)
                throw new ArgumentException("dimensions must be at most " + vector.Length + " for this model.");
            return EmbeddingFormatter.Truncate(vector, dimensions.Value);
        }

        /// <summary>Execute the compatible inference request. Returns null after streaming, otherwise a response object.</summary>
        public async Task<object?> GenerateCompletion(
            ApiRequest req,
            OpenAIGenerateCompletionRequest gcr,
            CancellationToken token = default)
        {
            ArgumentNullException.ThrowIfNull(req);
            using Activity requestSpan = SharpAITelemetry.StartInference("completion", gcr?.Model);

            ArgumentNullException.ThrowIfNull(gcr);
            if (String.IsNullOrEmpty(gcr.Model))
            {
                req.Http.Response.StatusCode = 400;

                return new OpenAIError
                {
                    Error = new OpenAIErrorDetails
                    {
                        Message = "you must provide a model parameter",
                        Type = "invalid_request_error",
                        Parameters = null,
                        Code = null
                    }
                };
            }

            req.Http.Response.ContentType = Constants.JsonContentType;

            // Modelfile-equivalent presets (W5.T4): when the requested model names a preset, run its base
            // model and apply the preset's defaults (system prompt, temperature, max tokens, stop) below.
            ModelPreset? preset = _Models.FindPreset(gcr.Model);
            string effectiveModel = preset != null ? preset.ModelName : gcr.Model;

            ModelFile? modelFile = _Models.Find(effectiveModel);
            if (modelFile == null)
            {
                SharpAI.Logging.JsonLog.Warn(_Logging, _Header + "model " + effectiveModel + " not found");

                req.Http.Response.StatusCode = 404;

                return new OpenAIError
                {
                    Error = new OpenAIErrorDetails
                    {
                        Message = "The model `" + gcr.Model + "` does not exist or you do not have access to it.",
                        Type = "invalid_request_error",
                        Parameters = null,
                        Code = "model_not_found"
                    }
                };
            }

            int choiceCount = gcr.N ?? 1;
            int candidateCount = gcr.BestOf ?? choiceCount;
            if (choiceCount > _MaxChoices) return InvalidRequest(req, "n must be at most " + _MaxChoices + ".", "n");
            if (candidateCount < choiceCount) return InvalidRequest(req, "best_of must be greater than or equal to n.", "best_of");
            if (candidateCount > _MaxChoices) return InvalidRequest(req, "best_of must be at most " + _MaxChoices + ".", "best_of");
            if (gcr.Stream == true && candidateCount > choiceCount) return InvalidRequest(req, "best_of cannot be used with stream.", "best_of");
            Dictionary<int, float>? logitBias = ParseLogitBias(gcr.LogitBias);

            string enginePath = _Models.GetPath(modelFile);
            bool wasLoaded = _Models.IsLoaded(enginePath);
            LlamaSharpEngine engine = await _Models.LoadAsync(enginePath, token).ConfigureAwait(false);
            InferenceStatistics statistics = new InferenceStatistics(wasLoaded ? 0 : engine.LoadDurationNanoseconds);
            _Transport.Attach(req.Http, statistics);

            if (!engine.SupportsGeneration)
            {
                SharpAI.Logging.JsonLog.Warn(_Logging, _Header + "model '" + gcr.Model + "' does not support completions");

                req.Http.Response.StatusCode = 403;

                return new OpenAIError
                {
                    Error = new OpenAIErrorDetails
                    {
                        Message = "You are not allowed to generate completions from this model",
                        Type = "invalid_request_error",
                        Parameters = "model",
                        Code = null
                    }
                };
            }

            string[] prompts = gcr.GetPrompts();
            if (prompts == null || prompts.Length == 0 || prompts.Any(String.IsNullOrEmpty))
            {
                req.Http.Response.StatusCode = 400;
                return new OpenAIError { Error = new OpenAIErrorDetails { Message = "A non-empty prompt or prompt array is required.", Type = "invalid_request_error", Parameters = "prompt" } };
            }

            int maxTokens = gcr.MaxTokens ?? preset?.MaxTokens ?? 128;
            float temperature = gcr.Temperature ?? preset?.Temperature ?? 0.6f;
            string[]? stop = MergeStop(NormalizeStop(gcr.Stop), preset?.Stop);
            string[] modelPrompts = new string[prompts.Length];
            for (int i = 0; i < prompts.Length; i++)
            {
                modelPrompts[i] = String.IsNullOrEmpty(gcr.Suffix) ? prompts[i] : engine.BuildFillInMiddlePrompt(prompts[i], gcr.Suffix);
                engine.ValidateContext(modelPrompts[i], maxTokens);
            }

            OpenAIGenerateCompletionResult result = new OpenAIGenerateCompletionResult
            {
                Id = req.Http.Response.Headers.Get(Constants.RequestIdHeader), Object = "text_completion",
                Created = ToUnixTimestamp(DateTime.UtcNow), Model = gcr.Model, Choices = new List<OpenAICompletionChoice>()
            };

            if (gcr.Stream != true)
            {
                for (int p = 0; p < prompts.Length; p++)
                {
                    List<CompletionCandidate> candidates = new List<CompletionCandidate>();
                    for (int c = 0; c < candidateCount; c++)
                    {
                        TokenLogprobCollector? collector = gcr.Logprobs.HasValue || candidateCount > choiceCount ? new TokenLogprobCollector(gcr.Logprobs ?? 0) : null;
                        int before = statistics.CompletionTokens;
                        StringBuilder generated = new StringBuilder();
                        await foreach (string piece in engine.GenerateTextStreamAsync(modelPrompts[p], maxTokens, temperature, stop, null, token, statistics,
                            BuildSampling(gcr.TopP, gcr.PresencePenalty, gcr.FrequencyPenalty, ChoiceSeed(gcr.Seed, c), collector, logitBias)).ConfigureAwait(false))
                        {
                            generated.Append(piece);
                        }
                        string output = generated.ToString();
                        candidates.Add(new CompletionCandidate
                        {
                            Text = output,
                            Logprobs = collector,
                            FinishReason = statistics.CompletionTokens - before >= maxTokens ? "length" : "stop"
                        });
                    }

                    if (candidateCount > choiceCount)
                        candidates = candidates.OrderByDescending(item => item.Logprobs != null ? item.Logprobs.TotalLogprob / Math.Max(1, item.Logprobs.Entries.Count) : 0).Take(choiceCount).ToList();

                    for (int c = 0; c < candidates.Count; c++)
                    {
                        string echoed = gcr.Echo == true ? prompts[p] : String.Empty;
                        result.Choices.Add(new OpenAICompletionChoice
                        {
                            Text = echoed + candidates[c].Text,
                            Index = p * choiceCount + c,
                            Logprobs = gcr.Logprobs.HasValue ? ToCompletionLogprobs(candidates[c].Logprobs, echoed.Length) : null,
                            FinishReason = candidates[c].FinishReason
                        });
                    }
                }
                result.Usage = statistics.ToUsage();
                return result;
            }

            req.Http.Response.ContentType = Constants.EventStreamContentType;
            req.Http.Response.ServerSentEvents = true;
            for (int p = 0; p < prompts.Length; p++)
            {
                for (int c = 0; c < choiceCount; c++)
                {
                    int index = p * choiceCount + c;
                    TokenLogprobCollector? collector = gcr.Logprobs.HasValue ? new TokenLogprobCollector(gcr.Logprobs.Value) : null;
                    int sent = 0;
                    int offset = 0;
                    int before = statistics.CompletionTokens;
                    if (gcr.Echo == true)
                    {
                        await SendCompletionChunk(req, result, index, prompts[p], null, null, token).ConfigureAwait(false);
                        offset = prompts[p].Length;
                    }
                    await foreach (string text in engine.GenerateTextStreamAsync(modelPrompts[p], maxTokens, temperature, stop, null, token, statistics,
                        BuildSampling(gcr.TopP, gcr.PresencePenalty, gcr.FrequencyPenalty, ChoiceSeed(gcr.Seed, c), collector, logitBias)).ConfigureAwait(false))
                    {
                        OpenAILogprobs? chunkLogprobs = null;
                        if (collector != null)
                        {
                            chunkLogprobs = ToCompletionLogprobs(collector, offset, sent);
                            sent = collector.Entries.Count;
                        }
                        await SendCompletionChunk(req, result, index, text, null, chunkLogprobs, token).ConfigureAwait(false);
                        offset += text.Length;
                    }
                    await SendCompletionChunk(req, result, index, "", statistics.CompletionTokens - before >= maxTokens ? "length" : "stop", null, token).ConfigureAwait(false);
                }
            }
            if (gcr.StreamOptions?.IncludeUsage == true)
            {
                await _Transport.SendEvent(req, new ServerSentEvent { Data = _Serializer.SerializeJson(new
                {
                    id = result.Id, @object = result.Object, created = result.Created, model = result.Model,
                    choices = Array.Empty<object>(), usage = statistics.ToUsage()
                }, false) }, false, token).ConfigureAwait(false);
            }
            await _Transport.SendEvent(req, new ServerSentEvent { Data = "[DONE]" }, true, token).ConfigureAwait(false);
            return null;
        }

        /// <summary>Execute the compatible inference request. Returns null after streaming, otherwise a response object.</summary>
        public async Task<object?> GenerateChatCompletion(
            ApiRequest req,
            OpenAIGenerateChatCompletionRequest gcr,
            CancellationToken token = default)
        {
            ArgumentNullException.ThrowIfNull(req);
            using Activity requestSpan = SharpAITelemetry.StartInference("chat", gcr?.Model);

            ArgumentNullException.ThrowIfNull(gcr);
            if (String.IsNullOrEmpty(gcr.Model))
            {
                req.Http.Response.StatusCode = 400;

                return new OpenAIError
                {
                    Error = new OpenAIErrorDetails
                    {
                        Message = "you must provide a model parameter",
                        Type = "invalid_request_error",
                        Parameters = null,
                        Code = null
                    }
                };
            }

            if (gcr.Messages == null || gcr.Messages.Count == 0)
                return InvalidRequest(req, "'messages' must contain at least one message.", "messages");

            req.Http.Response.ContentType = Constants.JsonContentType;

            // Modelfile-equivalent presets (W5.T4): when the requested model names a preset, run its base
            // model and apply the preset's defaults (system prompt, temperature, max tokens, stop) below.
            ModelPreset? preset = _Models.FindPreset(gcr.Model);
            string effectiveModel = preset != null ? preset.ModelName : gcr.Model;

            ModelFile? modelFile = _Models.Find(effectiveModel);
            if (modelFile == null)
            {
                SharpAI.Logging.JsonLog.Warn(_Logging, _Header + "model " + effectiveModel + " not found");

                req.Http.Response.StatusCode = 404;

                return new OpenAIError
                {
                    Error = new OpenAIErrorDetails
                    {
                        Message = "The model `" + gcr.Model + "` does not exist or you do not have access to it.",
                        Type = "invalid_request_error",
                        Parameters = null,
                        Code = "model_not_found"
                    }
                };
            }

            int choiceCount = gcr.N ?? 1;
            if (choiceCount > _MaxChoices) return InvalidRequest(req, "n must be at most " + _MaxChoices + ".", "n");
            Dictionary<int, float>? logitBias = ParseLogitBias(gcr.LogitBias);
            int topLogprobs = gcr.TopLogprobs ?? 0;
            if (topLogprobs > 0 && gcr.Logprobs != true) return InvalidRequest(req, "top_logprobs requires logprobs to be true.", "top_logprobs");

            // Parse every message before loading the model so malformed content fails fast with a 400.
            List<ChatMessage> messages = BuildChatMessages(gcr.Messages);

            string enginePath = _Models.GetPath(modelFile);
            bool wasLoaded = _Models.IsLoaded(enginePath);
            LlamaSharpEngine engine = await _Models.LoadAsync(enginePath, token).ConfigureAwait(false);
            InferenceStatistics statistics = new InferenceStatistics(wasLoaded ? 0 : engine.LoadDurationNanoseconds);
            _Transport.Attach(req.Http, statistics);

            if (!engine.SupportsGeneration)
            {
                SharpAI.Logging.JsonLog.Warn(_Logging, _Header + "model '" + gcr.Model + "' does not support completions");

                req.Http.Response.StatusCode = 403;

                return new OpenAIError
                {
                    Error = new OpenAIErrorDetails
                    {
                        Message = "You are not allowed to generate completions from this model",
                        Type = "invalid_request_error",
                        Parameters = "model",
                        Code = null
                    }
                };
            }

            List<MediaInput> media = CollectMedia(messages);
            ValidateMediaSupport(engine, media, gcr.Model);

            // Preset defaults (W5.T4): a preset system prompt is applied when the request carries no system
            // message; temperature/max-tokens/stop fall back to the preset when the request omits them.
            if (preset != null) ApplyPresetSystemPrompt(messages, preset.SystemPrompt);
            int effectiveMaxTokens = gcr.MaxCompletionTokens ?? gcr.MaxTokens ?? preset?.MaxTokens ?? 128;
            float effectiveTemperature = gcr.Temperature ?? preset?.Temperature ?? 0.6f;
            string[]? effectiveStop = MergeStop(NormalizeStop(gcr.Stop), preset?.Stop);

            // Tool/function calling (W4.T1): when the caller supplies tools and does not disable them via
            // tool_choice, inject a system instruction describing the tools in the <tool_call>{...} format
            // that ToolCallParser understands, then parse the model's output back into tool_calls below.
            List<ToolDefinition> toolDefinitions = ToolRequestMapper.FromOpenAI(gcr.Tools);
            bool toolsRequested = toolDefinitions.Count > 0 && ToolChoiceAllowsCalls(gcr.ToolChoice);
            if (toolsRequested) InjectToolInstruction(messages, toolDefinitions, ToolChoiceRequired(gcr.ToolChoice), ToolChoiceName(gcr.ToolChoice));
            bool singleToolCall = gcr.ParallelToolCalls == false;

            // JSON mode / structured outputs (W4.T4): when response_format requests JSON and tools are not in
            // play, constrain decoding with a JSON GBNF grammar so the output is guaranteed valid JSON.
            string? jsonGrammar = toolsRequested ? null : JsonGrammar.ForOpenAIResponseFormat(gcr.ResponseFormat);

            // Prefer the model's embedded GGUF chat template; fall back to the family template.
            ChatTemplateResult templateResult = _Models.FormatChat(engine, modelFile, messages);
            ReasoningModeEnum reasoningMode = String.Equals(gcr.ReasoningEffort, "none", StringComparison.Ordinal) ? ReasoningModeEnum.Suppress : ReasoningModeEnum.Split;
            string prompt = PrepareReasoningPrompt(templateResult.Prompt, reasoningMode, engine);
            bool startInsideReasoning = ReasoningSplitter.PromptOpensReasoning(prompt);

            engine.ValidateContext(prompt, media, effectiveMaxTokens);

            string requestId = req.Http.Response.Headers.Get(Constants.RequestIdHeader) ?? Guid.NewGuid().ToString();
            long created = ToUnixTimestamp(DateTime.UtcNow);

            if (gcr.Stream != true)
            {
                OpenAIGenerateChatCompletionResult ret = new OpenAIGenerateChatCompletionResult
                {
                    Id = requestId,
                    Object = "chat.completion",
                    Created = created,
                    Model = gcr.Model,
                    Usage = null,
                    Choices = new List<OpenAIChatChoice>()
                };
                int reasoningTokens = 0;

                for (int c = 0; c < choiceCount; c++)
                {
                    TokenLogprobCollector? collector = gcr.Logprobs == true ? new TokenLogprobCollector(topLogprobs) : null;
                    ChatStreamProcessor processor = new ChatStreamProcessor(reasoningMode, startInsideReasoning, toolsRequested, singleToolCall);
                    int before = statistics.CompletionTokens;
                    await foreach (string curr in engine.GenerateChatCompletionStreamAsync(prompt, media, effectiveMaxTokens, effectiveTemperature,
                        effectiveStop, jsonGrammar, token, statistics,
                        BuildSampling(gcr.TopP, gcr.PresencePenalty, gcr.FrequencyPenalty, ChoiceSeed(gcr.Seed, c), collector, logitBias)).ConfigureAwait(false))
                    {
                        processor.Process(curr);
                    }
                    processor.Finish();
                    if (processor.Reasoning.Length > 0) reasoningTokens += engine.CountTokens(processor.Reasoning, false, true);

                    bool calledTools = processor.ToolCalls.Count > 0;
                    ret.Choices.Add(new OpenAIChatChoice
                    {
                        Index = c,
                        Message = new OpenAIChatMessage
                        {
                            Role = "assistant",
                            Content = calledTools && processor.Content.Length == 0 ? null : processor.Content,
                            ReasoningContent = processor.Reasoning.Length > 0 ? processor.Reasoning : null,
                            ToolCalls = calledTools ? ToolResponseMapper.ToOpenAI(processor.ToolCalls) : null
                        },
                        Logprobs = collector != null ? ToChatLogprobs(collector, 0) : null,
                        FinishReason = calledTools ? "tool_calls" : statistics.CompletionTokens - before >= effectiveMaxTokens ? "length" : "stop"
                    });
                }

                ret.Usage = statistics.ToUsage();
                if (reasoningTokens > 0)
                {
                    if (ret.Usage.CompletionTokensDetails == null) ret.Usage.CompletionTokensDetails = new OpenAICompletionTokensDetails();
                    ret.Usage.CompletionTokensDetails.ReasoningTokens = reasoningTokens;
                }
                return ret;
            }

            req.Http.Response.ContentType = Constants.EventStreamContentType;
            req.Http.Response.ServerSentEvents = true;

            for (int c = 0; c < choiceCount; c++)
            {
                TokenLogprobCollector? collector = gcr.Logprobs == true ? new TokenLogprobCollector(topLogprobs) : null;
                ChatStreamProcessor processor = new ChatStreamProcessor(reasoningMode, startInsideReasoning, toolsRequested, singleToolCall);
                int sentLogprobs = 0;
                int before = statistics.CompletionTokens;

                await SendChatChunk(req, requestId, created, gcr.Model, c, new OpenAIChatMessage { Role = "assistant", Content = "" }, null, null, token).ConfigureAwait(false);

                await foreach (string curr in engine.GenerateChatCompletionStreamAsync(prompt, media, effectiveMaxTokens, effectiveTemperature,
                    effectiveStop, jsonGrammar, token, statistics,
                    BuildSampling(gcr.TopP, gcr.PresencePenalty, gcr.FrequencyPenalty, ChoiceSeed(gcr.Seed, c), collector, logitBias)).ConfigureAwait(false))
                {
                    ChatDelta delta = processor.Process(curr);
                    if (delta.IsEmpty) continue;
                    OpenAIChatLogprobs? chunkLogprobs = null;
                    if (collector != null)
                    {
                        chunkLogprobs = ToChatLogprobs(collector, sentLogprobs);
                        sentLogprobs = collector.Entries.Count;
                    }
                    await SendChatDelta(req, requestId, created, gcr.Model, c, delta, chunkLogprobs, token).ConfigureAwait(false);
                }

                ChatDelta final = processor.Finish();
                if (!final.IsEmpty)
                {
                    OpenAIChatLogprobs? chunkLogprobs = collector != null && collector.Entries.Count > sentLogprobs ? ToChatLogprobs(collector, sentLogprobs) : null;
                    if (collector != null) sentLogprobs = collector.Entries.Count;
                    await SendChatDelta(req, requestId, created, gcr.Model, c, final, chunkLogprobs, token).ConfigureAwait(false);
                }

                string finishReason = statistics.CompletionTokens - before >= effectiveMaxTokens ? "length" : "stop";
                if (processor.ToolCalls.Count > 0)
                {
                    List<OpenAIToolCall> calls = ToolResponseMapper.ToOpenAI(processor.ToolCalls);
                    for (int i = 0; i < calls.Count; i++) calls[i].Index = i;
                    await SendChatChunk(req, requestId, created, gcr.Model, c, new OpenAIChatMessage { ToolCalls = calls }, null, null, token).ConfigureAwait(false);
                    finishReason = "tool_calls";
                }

                await _Transport.SendEvent(req, new ServerSentEvent { Data = _Serializer.SerializeJson(new
                {
                    id = requestId, @object = "chat.completion.chunk",
                    created = created, model = gcr.Model,
                    choices = new object[] { new { index = c, delta = new { }, finish_reason = finishReason } }, usage = (object?)null
                }, false) }, false, token).ConfigureAwait(false);
            }

            if (gcr.StreamOptions?.IncludeUsage == true)
            {
                await _Transport.SendEvent(req, new ServerSentEvent { Data = _Serializer.SerializeJson(new
                {
                    id = requestId,
                    @object = "chat.completion.chunk",
                    created = created, model = gcr.Model,
                    choices = Array.Empty<object>(), usage = statistics.ToUsage()
                }, false) }, false, token).ConfigureAwait(false);
            }

            await _Transport.SendEvent(req, new ServerSentEvent { Data = "[DONE]" }, true, token).ConfigureAwait(false);
            return null;
        }

        private async Task SendChatDelta(ApiRequest req, string requestId, long created, string model, int index, ChatDelta delta,
            OpenAIChatLogprobs? logprobs, CancellationToken token)
        {
            OpenAIChatMessage message = new OpenAIChatMessage
            {
                Content = delta.Content.Length > 0 ? delta.Content : null,
                ReasoningContent = delta.Reasoning.Length > 0 ? delta.Reasoning : null
            };
            await SendChatChunk(req, requestId, created, model, index, message, null, logprobs, token).ConfigureAwait(false);
        }

        private async Task SendChatChunk(ApiRequest req, string requestId, long created, string model, int index, OpenAIChatMessage delta,
            string? finishReason, OpenAIChatLogprobs? logprobs, CancellationToken token)
        {
            OpenAIGenerateChatCompletionResult chunk = new OpenAIGenerateChatCompletionResult
            {
                Id = requestId,
                Object = "chat.completion.chunk",
                Created = created,
                Model = model,
                Usage = null,
                Choices = new List<OpenAIChatChoice>
                {
                    new OpenAIChatChoice { Index = index, Delta = delta, Logprobs = logprobs, FinishReason = finishReason }
                }
            };
            await _Transport.SendEvent(req, new ServerSentEvent { Data = _Serializer.SerializeJson(chunk, false) }, false, token).ConfigureAwait(false);
        }

        private async Task SendCompletionChunk(ApiRequest req, OpenAIGenerateCompletionResult result, int index, string text,
            string? finishReason, OpenAILogprobs? logprobs, CancellationToken token)
        {
            await _Transport.SendEvent(req, new ServerSentEvent { Data = _Serializer.SerializeJson(new
            {
                id = result.Id, @object = result.Object, created = result.Created, model = result.Model,
                choices = new object[] { new { text = text, index = index, logprobs = logprobs, finish_reason = finishReason } }, usage = (object?)null
            }, false) }, false, token).ConfigureAwait(false);
        }

        private object InvalidRequest(ApiRequest req, string message, string parameter)
        {
            req.Http.Response.StatusCode = 400;
            return new OpenAIError
            {
                Error = new OpenAIErrorDetails { Message = message, Type = "invalid_request_error", Parameters = parameter, Code = null }
            };
        }

        private long ToUnixTimestamp(DateTime dateTime)
        {
            DateTime epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            double unixTime = (dateTime.ToUniversalTime() - epoch).TotalSeconds;
            return (long)unixTime;
        }

        // Convert OpenAI messages to prompt messages. Content arrays are parsed into text plus media; assistant
        // tool calls are replayed in the <tool_call> format; tool results become <tool_response> user turns that
        // name the tool, found from the tool_call_id of the earlier assistant call.
        private static List<ChatMessage> BuildChatMessages(List<OpenAIChatMessage> source)
        {
            List<ChatMessage> messages = new List<ChatMessage>();
            Dictionary<string, string> toolNames = new Dictionary<string, string>(StringComparer.Ordinal);

            foreach (OpenAIChatMessage msg in source)
            {
                if (msg == null) continue;
                OpenAIMessageContent content = OpenAIContentParser.Parse(msg.Content);
                string role = String.IsNullOrEmpty(msg.Role) ? "user" : msg.Role;

                if (role == "tool")
                {
                    string toolName = msg.Name;
                    if (String.IsNullOrEmpty(toolName) && !String.IsNullOrEmpty(msg.ToolCallId)) toolNames.TryGetValue(msg.ToolCallId, out toolName!);
                    ToolHistoryRenderer.AddResult(messages, toolName, content.Text);
                    continue;
                }

                string text = content.Text;
                if (role == "assistant" && msg.ToolCalls != null && msg.ToolCalls.Count > 0)
                {
                    List<ParsedToolCall> calls = new List<ParsedToolCall>();
                    foreach (OpenAIToolCall call in msg.ToolCalls)
                    {
                        if (call?.Function == null || String.IsNullOrEmpty(call.Function.Name)) continue;
                        calls.Add(new ParsedToolCall { Name = call.Function.Name, ArgumentsJson = call.Function.Arguments });
                        if (!String.IsNullOrEmpty(call.Id)) toolNames[call.Id] = call.Function.Name;
                    }
                    text = ToolHistoryRenderer.RenderAssistant(text, calls);
                }

                ChatMessage message = new ChatMessage { Role = role, Content = text, Timestamp = DateTime.UtcNow };
                if (content.Media.Count > 0)
                {
                    message.Media = new List<MediaInput>();
                    foreach (OpenAIContentMedia part in content.Media) message.Media.Add(ToMediaInput(part));
                }
                messages.Add(message);
            }

            return messages;
        }

        private static MediaInput ToMediaInput(OpenAIContentMedia part)
        {
            if (part.Kind == "audio")
            {
                string? format = String.IsNullOrEmpty(part.Format) ? null : part.Format.ToLowerInvariant();
                string? mediaType = format == null ? null : format == "mp3" ? "audio/mpeg" : "audio/" + format;
                return MediaInput.FromBase64(part.Data, mediaType);
            }

            if (part.Url != null && part.Url.StartsWith("data:", StringComparison.OrdinalIgnoreCase)) return MediaInput.FromBase64(part.Url);
            if (part.Url != null && (part.Url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || part.Url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)))
                throw new NotSupportedException("Remote image URLs are not fetched. Send the image inline as a data: URL (data:image/png;base64,...).");
            return MediaInput.FromBase64(part.Url ?? String.Empty);
        }

        private static List<MediaInput> CollectMedia(List<ChatMessage> messages)
        {
            List<MediaInput> media = new List<MediaInput>();
            foreach (ChatMessage message in messages)
            {
                if (message.Media != null) media.AddRange(message.Media);
            }
            return media;
        }

        private static void ValidateMediaSupport(LlamaSharpEngine engine, List<MediaInput> media, string model)
        {
            MediaSupport.Validate(engine, media, model);
        }

        // Prepare the rendered prompt for the requested reasoning mode. When reasoning is suppressed and the template
        // opened a <think> block, close it immediately so the model answers without reasoning.
        private static int? ChoiceSeed(int? seed, int choice)
        {
            if (!seed.HasValue) return null;
            return unchecked(seed.Value + choice);
        }

        private static string PrepareReasoningPrompt(string prompt, ReasoningModeEnum mode, LlamaSharpEngine engine)
        {
            if (mode == ReasoningModeEnum.Suppress) return ReasoningSplitter.SuppressReasoning(prompt, engine.UsesThinkingTags);
            return prompt;
        }

        private static SharpAI.Models.Ollama.OllamaCompletionOptions BuildSampling(float? topP, float? presencePenalty, float? frequencyPenalty, int? seed,
            TokenLogprobCollector? collector, Dictionary<int, float>? logitBias)
        {
            return new SharpAI.Models.Ollama.OllamaCompletionOptions
            {
                TopP = topP,
                PresencePenalty = presencePenalty,
                FrequencyPenalty = frequencyPenalty,
                Seed = seed,
                LogprobCollector = collector,
                LogitBias = logitBias
            };
        }

        // OpenAI logit_bias maps token ids (as strings) to a bias from -100 to 100.
        private static Dictionary<int, float>? ParseLogitBias(Dictionary<string, float>? source)
        {
            if (source == null || source.Count == 0) return null;
            Dictionary<int, float> result = new Dictionary<int, float>();
            foreach (KeyValuePair<string, float> entry in source)
            {
                if (!Int32.TryParse(entry.Key, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int id) || id < 0)
                    throw new ArgumentException("logit_bias keys must be token ids; '" + entry.Key + "' is not.");
                if (entry.Value < -100 || entry.Value > 100)
                    throw new ArgumentException("logit_bias values must be between -100 and 100.");
                result[id] = entry.Value;
            }
            return result;
        }

        private static OpenAIChatLogprobs ToChatLogprobs(TokenLogprobCollector collector, int from)
        {
            OpenAIChatLogprobs result = new OpenAIChatLogprobs { Content = new List<OpenAIChatLogprobContent>() };
            for (int i = from; i < collector.Entries.Count; i++)
            {
                TokenLogprob entry = collector.Entries[i];
                OpenAIChatLogprobContent item = new OpenAIChatLogprobContent
                {
                    Token = entry.Token,
                    Logprob = entry.Logprob,
                    Bytes = TokenBytes(entry.Token),
                    TopLogprobs = new List<OpenAITopLogprob>()
                };
                foreach (TokenAlternative alternative in entry.TopAlternatives)
                    item.TopLogprobs.Add(new OpenAITopLogprob { Token = alternative.Token, Logprob = alternative.Logprob, Bytes = TokenBytes(alternative.Token) });
                result.Content.Add(item);
            }
            return result;
        }

        private static OpenAILogprobs? ToCompletionLogprobs(TokenLogprobCollector? collector, int textOffset, int from = 0)
        {
            if (collector == null) return null;
            OpenAILogprobs result = new OpenAILogprobs
            {
                Tokens = new List<string>(),
                TokenLogprobs = new List<float?>(),
                TopLogprobs = new List<Dictionary<string, float>>(),
                TextOffset = new List<int>()
            };
            int offset = textOffset;
            for (int i = from; i < collector.Entries.Count; i++)
            {
                TokenLogprob entry = collector.Entries[i];
                result.Tokens.Add(entry.Token);
                result.TokenLogprobs.Add(entry.Logprob);
                result.TextOffset.Add(offset);
                offset += entry.Token.Length;
                Dictionary<string, float> top = new Dictionary<string, float>(StringComparer.Ordinal);
                foreach (TokenAlternative alternative in entry.TopAlternatives)
                {
                    if (!top.ContainsKey(alternative.Token)) top[alternative.Token] = alternative.Logprob;
                }
                result.TopLogprobs.Add(top);
            }
            return result;
        }

        private static List<int> TokenBytes(string token)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(token ?? String.Empty);
            List<int> result = new List<int>(bytes.Length);
            foreach (byte b in bytes) result.Add(b);
            return result;
        }

        // OpenAI tool_choice may be "none" (disable), "auto"/"required" (allow), or an object naming a
        // specific function (allow). Only "none" disables tool calling; anything else permits it.
        private static bool ToolChoiceAllowsCalls(object toolChoice)
        {
            string? text = ToolChoiceText(toolChoice);
            return !String.Equals(text, "none", StringComparison.OrdinalIgnoreCase);
        }

        private static bool ToolChoiceRequired(object toolChoice)
        {
            return String.Equals(ToolChoiceText(toolChoice), "required", StringComparison.OrdinalIgnoreCase) || ToolChoiceName(toolChoice) != null;
        }

        // The function named by an object tool_choice: {"type":"function","function":{"name":"x"}}.
        private static string? ToolChoiceName(object toolChoice)
        {
            if (toolChoice is JsonElement element && element.ValueKind == JsonValueKind.Object
                && element.TryGetProperty("function", out JsonElement function) && function.ValueKind == JsonValueKind.Object
                && function.TryGetProperty("name", out JsonElement name) && name.ValueKind == JsonValueKind.String)
                return name.GetString();
            return null;
        }

        private static string? ToolChoiceText(object toolChoice)
        {
            if (toolChoice == null) return null;
            if (toolChoice is string s) return s;
            if (toolChoice is JsonElement element && element.ValueKind == JsonValueKind.String) return element.GetString();
            return null;
        }

        // Apply a preset's default system prompt: prepend it as a system message only when the request did
        // not already provide one (an explicit request system message takes precedence).
        private static void ApplyPresetSystemPrompt(List<ChatMessage> messages, string systemPrompt)
        {
            if (String.IsNullOrEmpty(systemPrompt)) return;

            for (int i = 0; i < messages.Count; i++)
            {
                if (String.Equals(messages[i].Role, "system", StringComparison.OrdinalIgnoreCase)) return;
            }

            messages.Insert(0, new ChatMessage { Role = "system", Content = systemPrompt, Timestamp = DateTime.UtcNow });
        }

        // Merge request stop sequences with a preset's, de-duplicating; returns null when the result is empty.
        private static string[]? MergeStop(string[]? requestStop, List<string>? presetStop)
        {
            List<string> merged = new List<string>();
            if (requestStop != null) merged.AddRange(requestStop);
            if (presetStop != null)
            {
                foreach (string s in presetStop)
                {
                    if (!String.IsNullOrEmpty(s) && !merged.Contains(s)) merged.Add(s);
                }
            }
            return merged.Count > 0 ? merged.ToArray() : null;
        }

        // Inject the tool-description system instruction. Appends to the first existing system message when
        // present (so a caller-provided system prompt is preserved), otherwise inserts a new system message
        // at the front.
        private static void InjectToolInstruction(List<ChatMessage> messages, List<ToolDefinition> tools, bool required, string? requiredName)
        {
            string instruction = ToolPromptBuilder.BuildSystemInstruction(tools, required, requiredName);
            if (String.IsNullOrEmpty(instruction)) return;

            for (int i = 0; i < messages.Count; i++)
            {
                if (String.Equals(messages[i].Role, "system", StringComparison.OrdinalIgnoreCase))
                {
                    messages[i].Content = (messages[i].Content ?? String.Empty).TrimEnd() + "\n\n" + instruction;
                    return;
                }
            }

            messages.Insert(0, new ChatMessage
            {
                Role = "system",
                Content = instruction,
                Timestamp = DateTime.UtcNow
            });
        }

        // OpenAI's `stop` field can be a string, an array of strings, or null.
        // Normalize to string[] for the engine.
        private static string[]? NormalizeStop(object stop)
        {
            if (stop == null) return null;

            if (stop is string s)
            {
                return string.IsNullOrEmpty(s) ? null : new[] { s };
            }

            if (stop is JsonElement element)
            {
                if (element.ValueKind == JsonValueKind.String)
                {
                    string? single = element.GetString();
                    return String.IsNullOrEmpty(single) ? null : new[] { single };
                }
                if (element.ValueKind == JsonValueKind.Array)
                {
                    List<string> items = new List<string>();
                    foreach (JsonElement item in element.EnumerateArray())
                    {
                        if (item.ValueKind == JsonValueKind.String && !String.IsNullOrEmpty(item.GetString())) items.Add(item.GetString()!);
                    }
                    return items.Count > 0 ? items.ToArray() : null;
                }
                return null;
            }

            if (stop is System.Collections.IEnumerable enumerable)
            {
                List<string> list = new List<string>();
                foreach (object item in enumerable)
                {
                    if (item == null) continue;
                    string? itemStr = item.ToString();
                    if (!string.IsNullOrEmpty(itemStr)) list.Add(itemStr);
                }
                return list.Count > 0 ? list.ToArray() : null;
            }

            return null;
        }
    }
}
