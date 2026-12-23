namespace SharpAI.Http.Responses
{
    using System;
    using System.Collections.Specialized;
    using WatsonWebserver.Core;

    /// <summary>
    /// Route paths of the Responses API, shared by both hosts. Thread-safe; all members are constant or stateless.
    /// </summary>
    public static class ResponsesRoutes
    {
        /// <summary><c>POST</c>: create a response.</summary>
        public const string Create = "/v1/responses";

        /// <summary><c>GET</c>: retrieve, <c>DELETE</c>: delete a stored response.</summary>
        public const string Item = "/v1/responses/{id}";

        /// <summary><c>GET</c>: list a stored response's input items.</summary>
        public const string InputItems = "/v1/responses/{id}/input_items";

        /// <summary><c>POST</c>: cancel a background response.</summary>
        public const string Cancel = "/v1/responses/{id}/cancel";

        /// <summary><c>POST</c>: count input tokens.</summary>
        public const string InputTokens = "/v1/responses/input_tokens";

        /// <summary><c>POST</c>: compact a conversation.</summary>
        public const string Compact = "/v1/responses/compact";

        /// <summary>
        /// Read the URL-decoded <c>{id}</c> route parameter.
        /// </summary>
        /// <param name="request">Request; must not be null.</param>
        /// <returns>The id, or null when absent.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="request"/> is null.</exception>
        public static string? GetId(ApiRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            NameValueCollection? parameters = request.Http.Request.Url.Parameters;
            string? id = parameters?["id"];
            if (String.IsNullOrEmpty(id)) return null;
            try { id = Uri.UnescapeDataString(id); }
            catch (UriFormatException) { }
            return String.IsNullOrWhiteSpace(id) ? null : id;
        }
    }
}
