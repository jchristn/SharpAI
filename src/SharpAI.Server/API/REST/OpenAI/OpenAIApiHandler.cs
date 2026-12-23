namespace SharpAI.Server.API.REST.OpenAI
{
    using System;
    using System.Threading;
    using System.Threading.Tasks;
    using SharpAI.Database.Interfaces;
    using SharpAI.Http;
    using SharpAI.Http.Audio;
    using SharpAI.Http.Files;
    using SharpAI.Http.Responses;
    using SharpAI.Models.OpenAI;
    using SharpAI.Hosting;
    using SharpAI.Serialization;
    using SharpAI.Server.Classes.Runtime;
    using SharpAI.Server.Classes.Settings;
    using SharpAI.Services;
    using SyslogLogging;
    using WatsonWebserver.Core;

    internal class OpenAIApiHandler
    {
        private readonly OpenAIInferenceHandler _Inference;
        private readonly ResponsesHandler _Responses;
        private readonly FilesHandler _Files;
        private readonly AudioTranscriptionHandler _Audio;

        internal ResponsesHandler Responses { get { return _Responses; } }
        internal FilesHandler Files { get { return _Files; } }
        internal AudioTranscriptionHandler Audio { get { return _Audio; } }

        internal OpenAIApiHandler(
            Settings settings,
            LoggingModule logging,
            Serializer serializer,
            ModelFileService modelFileService,
            ModelEngineService modelEngineService,
            HuggingFaceClient huggingFaceClient,
            IModelPresetMethods presets)
        {
            if (settings == null) throw new ArgumentNullException(nameof(settings));
            if (logging == null) throw new ArgumentNullException(nameof(logging));
            if (serializer == null) throw new ArgumentNullException(nameof(serializer));
            if (modelFileService == null) throw new ArgumentNullException(nameof(modelFileService));
            if (modelEngineService == null) throw new ArgumentNullException(nameof(modelEngineService));
            if (huggingFaceClient == null) throw new ArgumentNullException(nameof(huggingFaceClient));
            ManagedInferenceModels models = new ManagedInferenceModels(settings, modelFileService, modelEngineService, presets);
            CapturedInferenceTransport transport = new CapturedInferenceTransport();
            _Inference = new OpenAIInferenceHandler(models, transport, logging, serializer);
            _Responses = new ResponsesHandler(models, transport, logging, new ResponseStore());
            _Files = new FilesHandler(new FileStore(settings.Storage.FilesDirectory), logging) { MaxUploadBytes = settings.Storage.MaxUploadBytes };
            _Audio = new AudioTranscriptionHandler(models, transport, logging);
            SharpAI.Logging.JsonLog.Debug(logging, "[OpenAIApiHandler] initialized");
        }

        internal Task<object> GenerateEmbeddings(ApiRequest request, OpenAIGenerateEmbeddingsRequest body, CancellationToken token = default)
        { return _Inference.GenerateEmbeddings(request, body, token); }
        internal Task<object> GenerateCompletion(ApiRequest request, OpenAIGenerateCompletionRequest body, CancellationToken token = default)
        { return _Inference.GenerateCompletion(request, body, token); }
        internal Task<object> GenerateChatCompletion(ApiRequest request, OpenAIGenerateChatCompletionRequest body, string scope, CancellationToken token = default)
        { return _Inference.GenerateChatCompletion(request, body, FileResolver(scope), token); }
        internal IInputFileResolver FileResolver(string scope) { return new FileStoreResolver(_Files.Store, scope); }
    }
}
