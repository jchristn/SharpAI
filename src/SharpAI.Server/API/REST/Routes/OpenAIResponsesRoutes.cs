namespace SharpAI.Server.API.REST.Routes
{
    using System;
    using System.Threading;
    using SharpAI.Http.Audio;
    using SharpAI.Http.Files;
    using SharpAI.Http.Responses;
    using SharpAI.Security;
    using SharpAI.Server.API.REST.OpenAI;
    using WatsonWebserver.Core.OpenApi;

    /// <summary>
    /// Registrar for the OpenAI Responses (<c>/v1/responses*</c>), Files (<c>/v1/files*</c>), and audio
    /// (<c>/v1/audio/*</c>) endpoints. Stored responses and files are partitioned by the caller's tenant. Inference runs
    /// through <see cref="InferenceErrors.RunInference"/> for error-envelope parity. RBAC reuses the Inference resource
    /// type: Execute to generate, Read to retrieve or list, Write to upload or delete.
    /// </summary>
    internal static class OpenAIResponsesRoutes
    {
        #region Public-Methods

        /// <summary>
        /// Register the routes.
        /// </summary>
        /// <param name="ctx">Route context (control-plane configured).</param>
        /// <param name="handler">OpenAI API handler.</param>
        /// <param name="token">Server cancellation token.</param>
        public static void Register(RouteContext ctx, OpenAIApiHandler handler, CancellationToken token)
        {
            if (ctx == null) throw new ArgumentNullException(nameof(ctx));
            if (handler == null) throw new ArgumentNullException(nameof(handler));
            const string responsesTag = "OpenAI - Responses";
            const string filesTag = "OpenAI - Files";
            const string audioTag = "OpenAI - Audio";

            ctx.Server.Post(ResponsesRoutes.Create, async (req) =>
            {
                ctx.Auth.Authorize(req, ResourceTypes.Inference, OperationTypeEnum.Execute, null);
                string scope = RouteHelpers.TenantScope(req);
                return await InferenceErrors.RunInference(req, async () =>
                    await handler.Responses.CreateAsync(req, scope, handler.FileResolver(scope), token).ConfigureAwait(false)).ConfigureAwait(false);
            }, api => RouteHelpers.Describe(api, responsesTag, "Create a model response (OpenAI Responses API)")
                .WithDescription("OpenAI Responses API. input is a string or an array of items (message, function_call, function_call_output, reasoning, compaction); instructions, function tools (flat {type:\"function\", name, description, parameters, strict}), tool_choice, parallel_tool_calls, max_output_tokens, temperature, top_p, reasoning.effort (none disables thinking), text.format (text, json_object, json_schema), store (default true), previous_response_id, metadata, and seed are honored; other fields are accepted and ignored. Hosted tools and background=true return 400. stream=true sends typed server-sent events (event: response.created ... response.completed, each with an increasing sequence_number). input_image and input_file parts may reference files uploaded to /v1/files by file_id.")
                .WithRequestBody(OpenApiRequestBodyMetadata.Json(OpenApiSchemaMetadata.Create("object"), "Responses request", true))
                .WithResponse(200, OpenApiResponseMetadata.Json("Response object, or an event stream when stream is true", OpenApiSchemaMetadata.Create("object")))
                .WithResponse(404, OpenApiResponseMetadata.NotFound())
                .WithResponse(429, OpenApiResponseMetadata.Json("Server busy or at capacity — retry later", OpenApiSchemaMetadata.Create("object"))));

            ctx.Server.Post(ResponsesRoutes.InputTokens, async (req) =>
            {
                ctx.Auth.Authorize(req, ResourceTypes.Inference, OperationTypeEnum.Execute, null);
                string scope = RouteHelpers.TenantScope(req);
                return await InferenceErrors.RunInference(req, async () =>
                    await handler.Responses.CountInputTokensAsync(req, scope, handler.FileResolver(scope), token).ConfigureAwait(false)).ConfigureAwait(false);
            }, api => RouteHelpers.Describe(api, responsesTag, "Count input tokens (OpenAI Responses API)")
                .WithDescription("Renders a Responses request (instructions, input, previous_response_id history, and the tool instruction) with the model's chat template and returns {object:\"response.input_tokens\", input_tokens}. Loads the model. Images and audio count as their placeholder text.")
                .WithRequestBody(OpenApiRequestBodyMetadata.Json(OpenApiSchemaMetadata.Create("object"), "Responses request", true))
                .WithResponse(200, OpenApiResponseMetadata.Json("Input token count", OpenApiSchemaMetadata.Create("object"))));

            ctx.Server.Post(ResponsesRoutes.Compact, async (req) =>
            {
                ctx.Auth.Authorize(req, ResourceTypes.Inference, OperationTypeEnum.Execute, null);
                string scope = RouteHelpers.TenantScope(req);
                return await InferenceErrors.RunInference(req, async () =>
                    await handler.Responses.CompactAsync(req, scope, handler.FileResolver(scope), token).ConfigureAwait(false)).ConfigureAwait(false);
            }, api => RouteHelpers.Describe(api, responsesTag, "Compact a conversation (OpenAI Responses API)")
                .WithDescription("Summarizes the conversation (input after any previous_response_id history) with the model and returns {id, object:\"response.compaction\", created_at, model, output:[{type:\"compaction\", id, encrypted_content}], usage}. Send output verbatim as the next request's input, followed by new messages.")
                .WithRequestBody(OpenApiRequestBodyMetadata.Json(OpenApiSchemaMetadata.Create("object"), "Compaction request", true))
                .WithResponse(200, OpenApiResponseMetadata.Json("Compaction", OpenApiSchemaMetadata.Create("object"))));

            ctx.Server.Get(ResponsesRoutes.Item, async (req) =>
            {
                ctx.Auth.Authorize(req, ResourceTypes.Inference, OperationTypeEnum.Read, null);
                return await InferenceErrors.RunInference(req, async () =>
                    await handler.Responses.RetrieveAsync(req, RouteHelpers.TenantScope(req), token).ConfigureAwait(false)).ConfigureAwait(false);
            }, api => RouteHelpers.Describe(api, responsesTag, "Retrieve a stored response (OpenAI Responses API)")
                .WithDescription("Returns a response created with store=true by the caller's tenant. Stored responses are kept in memory (at most 1000, for 24 hours, least recently used evicted first) and are lost on restart. Unknown ids return 404.")
                .WithResponse(200, OpenApiResponseMetadata.Json("Response object", OpenApiSchemaMetadata.Create("object")))
                .WithResponse(404, OpenApiResponseMetadata.NotFound()));

            ctx.Server.Delete(ResponsesRoutes.Item, async (req) =>
            {
                ctx.Auth.Authorize(req, ResourceTypes.Inference, OperationTypeEnum.Write, null);
                return await InferenceErrors.RunInference(req, async () =>
                    await handler.Responses.DeleteAsync(req, RouteHelpers.TenantScope(req), token).ConfigureAwait(false)).ConfigureAwait(false);
            }, api => RouteHelpers.Describe(api, responsesTag, "Delete a stored response (OpenAI Responses API)")
                .WithDescription("Deletes a stored response and returns {id, object:\"response\", deleted:true}. Unknown ids return 404.")
                .WithResponse(200, OpenApiResponseMetadata.Json("Deletion confirmation", OpenApiSchemaMetadata.Create("object")))
                .WithResponse(404, OpenApiResponseMetadata.NotFound()));

            ctx.Server.Get(ResponsesRoutes.InputItems, async (req) =>
            {
                ctx.Auth.Authorize(req, ResourceTypes.Inference, OperationTypeEnum.Read, null);
                return await InferenceErrors.RunInference(req, async () =>
                    await handler.Responses.ListInputItemsAsync(req, RouteHelpers.TenantScope(req), token).ConfigureAwait(false)).ConfigureAwait(false);
            }, api => RouteHelpers.Describe(api, responsesTag, "List a stored response's input items (OpenAI Responses API)")
                .WithDescription("Returns {object:\"list\", data, first_id, last_id, has_more} over the input items of a stored response. Query: limit (1-100, default 20), order (asc or desc, default desc), after and before (item ids).")
                .WithResponse(200, OpenApiResponseMetadata.Json("Input item list", OpenApiSchemaMetadata.Create("object")))
                .WithResponse(404, OpenApiResponseMetadata.NotFound()));

            ctx.Server.Post(ResponsesRoutes.Cancel, async (req) =>
            {
                ctx.Auth.Authorize(req, ResourceTypes.Inference, OperationTypeEnum.Execute, null);
                return await InferenceErrors.RunInference(req, async () =>
                    await handler.Responses.CancelAsync(req, RouteHelpers.TenantScope(req), token).ConfigureAwait(false)).ConfigureAwait(false);
            }, api => RouteHelpers.Describe(api, responsesTag, "Cancel a background response (OpenAI Responses API)")
                .WithDescription("SharpAI has no background mode, so a stored response answers 400 invalid_request_error (\"Only background responses can be cancelled.\") and an unknown id answers 404.")
                .WithResponse(400, OpenApiResponseMetadata.Json("Not a background response", OpenApiSchemaMetadata.Create("object")))
                .WithResponse(404, OpenApiResponseMetadata.NotFound()));

            ctx.Server.Post(FilesRoutes.Collection, async (req) =>
            {
                ctx.Auth.Authorize(req, ResourceTypes.Inference, OperationTypeEnum.Write, null);
                return await InferenceErrors.RunInference(req, async () =>
                    await handler.Files.UploadAsync(req, RouteHelpers.TenantScope(req), token).ConfigureAwait(false)).ConfigureAwait(false);
            }, api => RouteHelpers.Describe(api, filesTag, "Upload a file (OpenAI Files API)")
                .WithDescription("multipart/form-data with file (required) and purpose (required, any non-empty string such as vision or user_data). Returns {id:\"file-...\", object:\"file\", bytes, created_at, filename, purpose, status:\"processed\", expires_at:null}. Files are stored per tenant under Storage.FilesDirectory; uploads larger than Storage.MaxUploadBytes (default 100 MiB) return 413. Reference the id in chat (file parts) or Responses (input_image/input_file) content.")
                .WithRequestBody(OpenApiRequestBodyMetadata.Multipart(OpenApiSchemaMetadata.Create("object"), "file and purpose", true))
                .WithResponse(200, OpenApiResponseMetadata.Json("File object", OpenApiSchemaMetadata.Create("object")))
                .WithResponse(413, OpenApiResponseMetadata.Json("Upload too large", OpenApiSchemaMetadata.Create("object"))));

            ctx.Server.Get(FilesRoutes.Collection, async (req) =>
            {
                ctx.Auth.Authorize(req, ResourceTypes.Inference, OperationTypeEnum.Read, null);
                return await InferenceErrors.RunInference(req, async () =>
                    await handler.Files.ListAsync(req, RouteHelpers.TenantScope(req), token).ConfigureAwait(false)).ConfigureAwait(false);
            }, api => RouteHelpers.Describe(api, filesTag, "List files (OpenAI Files API)")
                .WithDescription("Lists the caller tenant's files as {object:\"list\", data, first_id, last_id, has_more}. Query: purpose, limit (1-10000, default 10000), order (asc or desc by created_at, default desc), after (file id).")
                .WithResponse(200, OpenApiResponseMetadata.Json("File list", OpenApiSchemaMetadata.Create("object"))));

            ctx.Server.Get(FilesRoutes.Item, async (req) =>
            {
                ctx.Auth.Authorize(req, ResourceTypes.Inference, OperationTypeEnum.Read, null);
                return await InferenceErrors.RunInference(req, async () =>
                    await handler.Files.RetrieveAsync(req, RouteHelpers.TenantScope(req), token).ConfigureAwait(false)).ConfigureAwait(false);
            }, api => RouteHelpers.Describe(api, filesTag, "Retrieve file metadata (OpenAI Files API)")
                .WithDescription("Returns the file object. Unknown ids, or ids of another tenant, return 404.")
                .WithResponse(200, OpenApiResponseMetadata.Json("File object", OpenApiSchemaMetadata.Create("object")))
                .WithResponse(404, OpenApiResponseMetadata.NotFound()));

            ctx.Server.Get(FilesRoutes.Content, async (req) =>
            {
                ctx.Auth.Authorize(req, ResourceTypes.Inference, OperationTypeEnum.Read, null);
                return await InferenceErrors.RunInference(req, async () =>
                    await handler.Files.ContentAsync(req, RouteHelpers.TenantScope(req), token).ConfigureAwait(false)).ConfigureAwait(false);
            }, api => RouteHelpers.Describe(api, filesTag, "Download file content (OpenAI Files API)")
                .WithDescription("Returns the stored bytes with the content type recorded at upload.")
                .WithResponse(200, OpenApiResponseMetadata.Binary("File bytes", "application/octet-stream"))
                .WithResponse(404, OpenApiResponseMetadata.NotFound()));

            ctx.Server.Delete(FilesRoutes.Item, async (req) =>
            {
                ctx.Auth.Authorize(req, ResourceTypes.Inference, OperationTypeEnum.Write, null);
                return await InferenceErrors.RunInference(req, async () =>
                    await handler.Files.DeleteAsync(req, RouteHelpers.TenantScope(req), token).ConfigureAwait(false)).ConfigureAwait(false);
            }, api => RouteHelpers.Describe(api, filesTag, "Delete a file (OpenAI Files API)")
                .WithDescription("Deletes the file and returns {id, object:\"file\", deleted:true}. Unknown ids return 404.")
                .WithResponse(200, OpenApiResponseMetadata.Json("Deletion confirmation", OpenApiSchemaMetadata.Create("object")))
                .WithResponse(404, OpenApiResponseMetadata.NotFound()));

            foreach (bool translate in new[] { false, true })
            {
                bool translation = translate;
                ctx.Server.Post(translation ? AudioRoutes.Translations : AudioRoutes.Transcriptions, async (req) =>
                {
                    ctx.Auth.Authorize(req, ResourceTypes.Inference, OperationTypeEnum.Execute, null);
                    return await InferenceErrors.RunInference(req, async () =>
                        await handler.Audio.HandleAsync(req, translation, token).ConfigureAwait(false)).ConfigureAwait(false);
                }, api => RouteHelpers.Describe(api, audioTag, translation ? "Translate speech to English (OpenAI-compatible)" : "Transcribe speech (OpenAI-compatible)")
                    .WithDescription((translation ? "Translates speech into English text" : "Transcribes speech") + " with an audio-capable model (a GGUF with an audio mmproj projector, such as Ultravox); other models return 400. multipart/form-data: file (WAV, MP3, FLAC, or OGG; at most 25 MiB), model, optional " + (translation ? "" : "language, ") + "prompt, response_format (json default, text, verbose_json, srt, vtt), temperature (0-1), timestamp_granularities[] (segment level only: one segment spans the audio), stream (true sends transcript.text.delta and transcript.text.done events once the text is complete).")
                    .WithRequestBody(OpenApiRequestBodyMetadata.Multipart(OpenApiSchemaMetadata.Create("object"), "file, model, and options", true))
                    .WithResponse(200, OpenApiResponseMetadata.Json("Transcript", OpenApiSchemaMetadata.Create("object"))));
            }
        }

        #endregion
    }
}
