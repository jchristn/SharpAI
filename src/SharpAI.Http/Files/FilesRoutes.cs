namespace SharpAI.Http.Files
{
    using System;
    using WatsonWebserver.Core;

    /// <summary>
    /// Route paths of the Files API. Thread-safe; all members are constant or stateless.
    /// </summary>
    public static class FilesRoutes
    {
        /// <summary><c>POST</c>: upload, <c>GET</c>: list.</summary>
        public const string Collection = "/v1/files";

        /// <summary><c>GET</c>: metadata, <c>DELETE</c>: delete.</summary>
        public const string Item = "/v1/files/{id}";

        /// <summary><c>GET</c>: raw content.</summary>
        public const string Content = "/v1/files/{id}/content";

        /// <summary>
        /// Read the <c>{id}</c> route parameter.
        /// </summary>
        /// <param name="request">Request; must not be null.</param>
        /// <returns>The id, or null.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="request"/> is null.</exception>
        public static string? GetId(ApiRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            string? id = request.Http.Request.Url.Parameters?["id"];
            return String.IsNullOrWhiteSpace(id) ? null : id;
        }
    }
}
