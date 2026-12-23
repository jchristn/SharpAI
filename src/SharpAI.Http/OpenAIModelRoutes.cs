namespace SharpAI.Http
{
    using System;
    using System.Collections.Specialized;
    using SharpAI.Models;
    using WatsonWebserver.Core;

    /// <summary>
    /// Shared helpers for the OpenAI-compatible single-model routes (<c>GET</c>/<c>DELETE /v1/models/{id}</c>).
    /// Model names may contain a slash (for example <c>unsloth/Qwen3-GGUF</c>); Watson route parameters are
    /// single path segments and are not URL-decoded, so hosts register both <see cref="ModelRoute"/> (for
    /// <c>owner%2Fname</c> or slash-free names) and <see cref="OwnedModelRoute"/> (for the raw two-segment form),
    /// and read the name with <see cref="GetModelId"/>. Thread-safe; all members are stateless.
    /// </summary>
    public static class OpenAIModelRoutes
    {
        #region Public-Members

        /// <summary>Route for a single-segment (possibly URL-encoded) model id.</summary>
        public const string ModelRoute = "/v1/models/{id}";

        /// <summary>Route for a raw two-segment model id such as <c>owner/name</c>.</summary>
        public const string OwnedModelRoute = "/v1/models/{owner}/{name}";

        #endregion

        #region Public-Methods

        /// <summary>
        /// Read the URL-decoded model id from a request matched by <see cref="ModelRoute"/> or <see cref="OwnedModelRoute"/>.
        /// </summary>
        /// <param name="request">Request.</param>
        /// <returns>Model id, or null when absent.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="request"/> is null.</exception>
        public static string? GetModelId(ApiRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            NameValueCollection? parameters = request.Http.Request.Url.Parameters;
            if (parameters == null) return null;
            string? owner = parameters["owner"];
            string? name = parameters["name"];
            string? id = !String.IsNullOrEmpty(owner) && !String.IsNullOrEmpty(name) ? owner + "/" + name : parameters["id"];
            if (String.IsNullOrEmpty(id)) return null;
            try { id = Uri.UnescapeDataString(id); }
            catch (UriFormatException) { }
            return String.IsNullOrWhiteSpace(id) ? null : id;
        }

        /// <summary>
        /// Build the OpenAI model object <c>{id, object:"model", created, owned_by}</c>.
        /// </summary>
        /// <param name="model">Model.</param>
        /// <param name="id">Id to report; null uses the model name.</param>
        /// <returns>Model object.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="model"/> is null.</exception>
        public static object ToModelObject(ModelFile model, string? id = null)
        {
            ArgumentNullException.ThrowIfNull(model);
            DateTime created = DateTime.SpecifyKind(model.CreatedUtc, DateTimeKind.Utc);
            return new
            {
                id = id ?? model.Name,
                @object = "model",
                created = new DateTimeOffset(created).ToUnixTimeSeconds(),
                owned_by = "sharpai"
            };
        }

        /// <summary>
        /// Build the OpenAI deletion object <c>{id, object:"model", deleted:true}</c>.
        /// </summary>
        /// <param name="id">Deleted model id.</param>
        /// <returns>Deletion object.</returns>
        public static object ToDeletedObject(string id)
        {
            return new { id = id, @object = "model", deleted = true };
        }

        /// <summary>
        /// Set a 404 status and return the OpenAI error envelope
        /// <c>{error:{message, type:"invalid_request_error", param:"model", code:"model_not_found"}}</c>.
        /// </summary>
        /// <param name="request">Request.</param>
        /// <param name="id">Requested model id; null reports an empty id.</param>
        /// <returns>Error envelope object.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="request"/> is null.</exception>
        public static object NotFound(ApiRequest request, string? id)
        {
            ArgumentNullException.ThrowIfNull(request);
            request.Http.Response.StatusCode = 404;
            request.Http.Response.ContentType = "application/json";
            return new
            {
                error = new
                {
                    message = "The model '" + (id ?? String.Empty) + "' does not exist",
                    type = "invalid_request_error",
                    param = "model",
                    code = "model_not_found"
                }
            };
        }

        #endregion
    }
}
