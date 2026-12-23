namespace SharpAI.Serve
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Text.Json;
    using System.Text.Json.Nodes;
    using System.Threading;
    using System.Threading.Tasks;
    using SharpAI.Helpers;
    using SharpAI.Http;
    using SharpAI.Http.Audio;
    using SharpAI.Http.Responses;
    using SharpAI.Models;
    using SharpAI.Models.Ollama;
    using SharpAI.Models.OpenAI;
    using SharpAI.Serialization;
    using SyslogLogging;
    using WatsonWebserver;
    using WatsonWebserver.Core;

    internal sealed class ServeHost : IDisposable
    {
        private readonly ServeOptions _Options;
        private readonly SingleModel _Model;
        private readonly LoggingModule _Logging;
        private readonly ServeRequestLog _RequestLog;
        private readonly Webserver _Server;
        private readonly Serializer _Serializer = new Serializer();
        private readonly CancellationTokenSource _Stopping = new CancellationTokenSource();
        // Serve has one caller and no tenants: every stored response shares this scope.
        private const string _Scope = "local";
        private int _Active;
        private ModelCapabilityInfo? _Capabilities;
        private bool _Started;
        internal ServeHost(ServeOptions options, SingleModel model, LoggingModule logging)
        {
            _Options = options; _Model = model; _Logging = logging;
            ServeRequestLog transport = new ServeRequestLog(logging, options);
            _RequestLog = transport;
            WebserverSettings settings = new WebserverSettings { Hostname = options.Host, Port = options.Port };
            _Server = new Webserver(settings, NotFoundAsync);
            _Server.Routes.PreRouting = context =>
            {
                transport.Begin(context);
                context.Response.Headers.Add("Access-Control-Allow-Origin", "*");
                return Task.CompletedTask;
            };
            _Server.Routes.PostRouting = context => { transport.Complete(context); return Task.CompletedTask; };
            _Server.Routes.Preflight = async context =>
            {
                context.Response.StatusCode = 200;
                context.Response.Headers.Add("Access-Control-Allow-Methods", "GET, HEAD, POST, DELETE, OPTIONS");
                context.Response.Headers.Add("Access-Control-Allow-Headers", "Content-Type, Authorization");
                await context.Response.Send().ConfigureAwait(false);
            };
            _Server.Get("/health", request => Task.FromResult<object>(new { status = "healthy", version = ServeVersion.Current }));
            _Server.Head("/health", request => Task.FromResult<object?>(null));
            _Server.Get("/ready", request => Task.FromResult<object>(new { status = "ready", model = options.ModelName, context_size = model.ContextSize }));
            if (options.Api != "openai")
            {
                OllamaInferenceHandler ollama = new OllamaInferenceHandler(model, transport, logging, _Serializer);
                _Server.Get("/api/tags", request => Task.FromResult<object>(new { models = new[] { model.Metadata.ToOllamaModelDetails(Capabilities().Capabilities) } }));
                _Server.Get("/api/ps", request => Task.FromResult<object>(new { models = new[] { model.Metadata.ToOllamaModelDetails(Capabilities().Capabilities) } }));
                _Server.Get("/api/version", request => Task.FromResult<object>(new { version = ServeVersion.Current }));
                Post<OllamaShowModelInfoRequest>("/api/show", (request, body, token) => Task.FromResult<object?>(ShowModel()));
                Post<OllamaGenerateEmbeddingsRequest>("/api/embed", ollama.GenerateEmbeddings);
                Post<OllamaGenerateCompletionRequest>("/api/generate", ollama.GenerateCompletion);
                Post<OllamaGenerateChatCompletionRequest>("/api/chat", ollama.GenerateChatCompletion);
            }
            if (options.Api != "ollama")
            {
                OpenAIInferenceHandler openai = new OpenAIInferenceHandler(model, transport, logging, _Serializer);
                _Server.Get("/v1/models", request => Task.FromResult<object>(new
                {
                    @object = "list", data = new[] { new { id = options.ModelName, @object = "model", created = new DateTimeOffset(model.Metadata.CreatedUtc).ToUnixTimeSeconds(), owned_by = "sharpai" } }
                }));
                foreach (string route in new[] { OpenAIModelRoutes.ModelRoute, OpenAIModelRoutes.OwnedModelRoute })
                {
                    _Server.Get(route, request =>
                    {
                        string? id = OpenAIModelRoutes.GetModelId(request);
                        ModelFile? found = id == null ? null : model.Find(id);
                        return Task.FromResult<object>(found == null ? OpenAIModelRoutes.NotFound(request, id) : OpenAIModelRoutes.ToModelObject(found));
                    });
                }
                Post<OpenAIGenerateEmbeddingsRequest>("/v1/embeddings", openai.GenerateEmbeddings);
                Post<OpenAIGenerateCompletionRequest>("/v1/completions", openai.GenerateCompletion);
                Post<OpenAIGenerateChatCompletionRequest>("/v1/chat/completions", openai.GenerateChatCompletion);

                // Responses API with an in-memory store; Serve has no Files API, so file_id inputs answer 400.
                ResponsesHandler responses = new ResponsesHandler(model, transport, logging, new ResponseStore())
                {
                    DefaultMaxOutputTokens = options.MaxTokens,
                    DefaultTemperature = Math.Min(2f, options.Temperature),
                    DefaultSeed = options.Seed
                };
                AudioTranscriptionHandler audio = new AudioTranscriptionHandler(model, transport, logging);
                Route(HttpMethod.POST, ResponsesRoutes.Create, (request, token) => responses.CreateAsync(request, _Scope, null, token));
                Route(HttpMethod.POST, ResponsesRoutes.InputTokens, (request, token) => responses.CountInputTokensAsync(request, _Scope, null, token));
                Route(HttpMethod.POST, ResponsesRoutes.Compact, (request, token) => responses.CompactAsync(request, _Scope, null, token));
                Route(HttpMethod.GET, ResponsesRoutes.Item, (request, token) => responses.RetrieveAsync(request, _Scope, token));
                Route(HttpMethod.DELETE, ResponsesRoutes.Item, (request, token) => responses.DeleteAsync(request, _Scope, token));
                Route(HttpMethod.GET, ResponsesRoutes.InputItems, (request, token) => responses.ListInputItemsAsync(request, _Scope, token));
                Route(HttpMethod.POST, ResponsesRoutes.Cancel, (request, token) => responses.CancelAsync(request, _Scope, token));
                Route(HttpMethod.POST, AudioRoutes.Transcriptions, (request, token) => audio.HandleAsync(request, false, token));
                Route(HttpMethod.POST, AudioRoutes.Translations, (request, token) => audio.HandleAsync(request, true, token));
            }
        }
        internal async Task RunAsync(CancellationToken cancellationToken)
        {
            _Server.Start(); _Started = true;
            _Logging.Log(Severity.Info, "ready: " + _Options.ModelName + " on " + _Options.Host + ":" + _Options.Port.ToString(CultureInfo.InvariantCulture) + " (" + _Options.Api + ", context " + _Model.ContextSize.ToString(CultureInfo.InvariantCulture) + ").");
            try { await Task.Delay(Timeout.Infinite, cancellationToken).ConfigureAwait(false); }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
            finally
            {
                _Stopping.Cancel();
                _Server.Stop(); _Started = false;
                while (Volatile.Read(ref _Active) > 0) await Task.Delay(20, CancellationToken.None).ConfigureAwait(false);
            }
        }
        private void Post<T>(string path, Func<ApiRequest, T, CancellationToken, Task<object?>> handler) where T : class
        {
            _Server.Post(path, async request =>
            {
                Interlocked.Increment(ref _Active);
                using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(_Stopping.Token, request.CancellationToken);
                try
                {
                    return await InferenceErrors.RunInference(request, async () =>
                    {
                        object? lifecycle = LoadRequest(request, path);
                        if (lifecycle != null) return lifecycle;
                        T body;
                        try { body = ServeRequestDefaults.Read<T>(request.Http.Request.DataAsString, path, _Options, _Serializer); }
                        catch (JsonException error) { throw new WebserverException(ApiResultEnum.BadRequest, error.Message); }
                        catch (ArgumentException error) { throw new WebserverException(ApiResultEnum.BadRequest, error.Message); }
                        using JsonDocument raw = JsonDocument.Parse(request.Http.Request.DataAsString);
                        string name = ServeRequestDefaults.ModelName(raw.RootElement)!;
                        bool streaming = raw.RootElement.TryGetProperty("stream", out JsonElement stream) && stream.ValueKind is JsonValueKind.True or JsonValueKind.False ? stream.ValueKind == JsonValueKind.True : path is "/api/chat" or "/api/generate";
                        _RequestLog.Describe(request.Http, name, streaming);
                        ModelFile? metadata = _Model.Find(name);
                        if (metadata == null) throw new WebserverException(ApiResultEnum.NotFound, "Only model '" + _Options.ModelName + "' is served.");
                        bool embedding = path is "/api/embed" or "/v1/embeddings";
                        if (embedding && !metadata.Embeddings || !embedding && path != "/api/show" && !metadata.Completions)
                            throw new WebserverException(ApiResultEnum.Forbidden, "The configured model does not support this operation.");
                        return await handler(request, body, linked.Token).ConfigureAwait(false);
                    }).ConfigureAwait(false);
                }
                finally { Interlocked.Decrement(ref _Active); }
            });
        }
        // Routes whose handlers validate their own bodies (Responses JSON, multipart audio) and write their own responses.
        private void Route(HttpMethod method, string path, Func<ApiRequest, CancellationToken, Task<object?>> handler)
        {
            Func<ApiRequest, Task<object>> wrapped = async request =>
            {
                Interlocked.Increment(ref _Active);
                using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(_Stopping.Token, request.CancellationToken);
                try
                {
                    DescribeJson(request);
                    return (await InferenceErrors.RunInference(request, () => handler(request, linked.Token)).ConfigureAwait(false))!;
                }
                finally { Interlocked.Decrement(ref _Active); }
            };
            if (method == HttpMethod.GET) _Server.Get(path, wrapped);
            else if (method == HttpMethod.DELETE) _Server.Delete(path, wrapped);
            else _Server.Post(path, wrapped);
        }

        private void DescribeJson(ApiRequest request)
        {
            if (request.Http.Request.Method != HttpMethod.POST || SharpAI.Http.Multipart.MultipartFormParser.IsMultipart(request.Http.Request.ContentType)) return;
            try
            {
                using JsonDocument raw = JsonDocument.Parse(request.Http.Request.DataAsString);
                string? name = ServeRequestDefaults.ModelName(raw.RootElement);
                bool streaming = raw.RootElement.ValueKind == JsonValueKind.Object && raw.RootElement.TryGetProperty("stream", out JsonElement stream) && stream.ValueKind == JsonValueKind.True;
                if (name != null) _RequestLog.Describe(request.Http, name, streaming);
            }
            catch (JsonException) { }
        }

        private ModelCapabilityInfo Capabilities()
        {
            // Vision and audio come from the loaded projector (--mmproj or a sibling mmproj*.gguf), not a directory search.
            if (_Capabilities != null) return _Capabilities;
            try { _Capabilities = ModelCapabilityDetector.Detect(_Options.ModelPath, null, _Model.Metadata.Completions, _Model.Metadata.Embeddings); }
            catch (Exception error) when (error is System.IO.IOException || error is System.IO.InvalidDataException || error is UnauthorizedAccessException)
            {
                _Capabilities = new ModelCapabilityInfo { Capabilities = ModelCapabilityDetector.Basic(_Model.Metadata.Completions, _Model.Metadata.Embeddings) };
            }
            if (_Model.SupportsVision && !_Capabilities.Capabilities.Contains(ModelCapabilityDetector.Vision)) _Capabilities.Capabilities.Add(ModelCapabilityDetector.Vision);
            if (_Model.SupportsAudio && !_Capabilities.Capabilities.Contains(ModelCapabilityDetector.Audio)) _Capabilities.Capabilities.Add(ModelCapabilityDetector.Audio);
            return _Capabilities;
        }

        private object ShowModel()
        {
            ModelCapabilityInfo detected = Capabilities();
            ModelFile metadata = _Model.Metadata;
            string architecture = detected.Architecture ?? metadata.Family;
            Dictionary<string, object> modelInfo = new Dictionary<string, object>();
            if (!String.IsNullOrEmpty(architecture)) modelInfo["general.architecture"] = architecture;
            long? parameterCount = detected.ParameterCount ?? (metadata.ParameterCount > 0 ? metadata.ParameterCount : null);
            if (parameterCount != null) modelInfo["general.parameter_count"] = parameterCount.Value;
            if (!String.IsNullOrEmpty(architecture)) modelInfo[architecture + ".context_length"] = detected.ContextLength ?? _Model.ContextSize;
            modelInfo["sharpai.effective_context_length"] = _Model.ContextSize;
            return new
            {
                model = _Options.ModelName,
                modelfile = "",
                parameters = "",
                template = detected.ChatTemplate ?? "",
                details = new
                {
                    parent_model = "",
                    format = "gguf",
                    family = metadata.Family,
                    families = new[] { metadata.Family },
                    parameter_size = metadata.ParameterCount.ToString(CultureInfo.InvariantCulture)
                },
                model_info = modelInfo,
                capabilities = detected.Capabilities
            };
        }

        // Ollama semantics: /api/generate with an empty prompt or /api/chat with no messages only loads the model.
        // Serve keeps its single model resident for the process lifetime, so keep_alive (validated here) is not
        // applied and even keep_alive 0 answers done_reason "load".
        private object? LoadRequest(ApiRequest request, string path)
        {
            if (path != "/api/generate" && path != "/api/chat") return null;
            JsonObject? body;
            try { body = JsonNode.Parse(request.Http.Request.DataAsString) as JsonObject; }
            catch (JsonException) { return null; }
            if (body == null) return null;
            bool empty = path == "/api/generate"
                ? body["prompt"] == null || (body["prompt"] is JsonValue prompt && prompt.TryGetValue(out string? text) && String.IsNullOrEmpty(text))
                : body["messages"] == null || (body["messages"] is JsonArray messages && messages.Count == 0);
            if (!empty) return null;
            string? name = body["model"] is JsonValue value && value.TryGetValue(out string? model) ? model : null;
            if (String.IsNullOrWhiteSpace(name)) throw new WebserverException(ApiResultEnum.BadRequest, "A model name is required.");
            JsonNode? keepAlive = body["keep_alive"];
            if (keepAlive != null)
            {
                bool valid = keepAlive is JsonValue keep && (keep.TryGetValue(out double _) || (keep.TryGetValue(out string? duration) && KeepAliveParser.TryParse(duration, out TimeSpan? _)));
                if (!valid) throw new WebserverException(ApiResultEnum.BadRequest, "Invalid keep_alive value. Use a number of seconds or a duration such as \"5m\".");
            }
            _RequestLog.Describe(request.Http, name, false);
            if (_Model.Find(name) == null) throw new WebserverException(ApiResultEnum.NotFound, "Only model '" + _Options.ModelName + "' is served.");
            request.Http.Response.ContentType = "application/json";
            string createdAt = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffffffZ", CultureInfo.InvariantCulture);
            if (path == "/api/chat") return new { model = name, created_at = createdAt, message = new { role = "assistant", content = "" }, done = true, done_reason = "load" };
            return new { model = name, created_at = createdAt, response = "", done = true, done_reason = "load" };
        }

        private static async Task NotFoundAsync(HttpContextBase context)
        {
            context.Response.StatusCode = 404; context.Response.ContentType = "application/json";
            await context.Response.Send("{\"error\":\"No route matched this standalone serving mode.\"}").ConfigureAwait(false);
        }
        public void Dispose()
        {
            _Stopping.Cancel();
            if (_Started) _Server.Stop();
            _Server.Dispose(); _Stopping.Dispose();
        }
    }
}
