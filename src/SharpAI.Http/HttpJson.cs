namespace SharpAI.Http
{
    using System;
    using System.Text;
    using System.Text.Json.Nodes;
    using System.Threading;
    using System.Threading.Tasks;
    using SharpAI.Http.Responses;
    using WatsonWebserver.Core;

    /// <summary>
    /// Writes complete JSON, text, and OpenAI error responses directly, so explicit nulls and exact content types survive
    /// independent of the host's serializer. Handlers that use it return null to their route. Stateless and thread-safe.
    /// </summary>
    public static class HttpJson
    {
        /// <summary>
        /// Send a JSON body.
        /// </summary>
        /// <param name="request">Request; must not be null.</param>
        /// <param name="status">HTTP status.</param>
        /// <param name="body">Body; null sends the JSON literal null.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>Always null, for the route to return.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="request"/> is null.</exception>
        public static async Task<object?> SendJsonAsync(ApiRequest request, int status, JsonNode? body, CancellationToken token)
        {
            ArgumentNullException.ThrowIfNull(request);
            return await SendTextAsync(request, status, "application/json", ResponsesJson.Serialize(body), token).ConfigureAwait(false);
        }

        /// <summary>
        /// Send a text body.
        /// </summary>
        /// <param name="request">Request; must not be null.</param>
        /// <param name="status">HTTP status.</param>
        /// <param name="contentType">Content type, for example <c>text/plain; charset=utf-8</c>.</param>
        /// <param name="text">Body; null sends an empty body.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>Always null, for the route to return.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="request"/> is null.</exception>
        public static async Task<object?> SendTextAsync(ApiRequest request, int status, string contentType, string? text, CancellationToken token)
        {
            ArgumentNullException.ThrowIfNull(request);
            return await SendBytesAsync(request, status, contentType, Encoding.UTF8.GetBytes(text ?? String.Empty), token).ConfigureAwait(false);
        }

        /// <summary>
        /// Send a binary body.
        /// </summary>
        /// <param name="request">Request; must not be null.</param>
        /// <param name="status">HTTP status.</param>
        /// <param name="contentType">Content type.</param>
        /// <param name="data">Body; null sends an empty body.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>Always null, for the route to return.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="request"/> is null.</exception>
        public static async Task<object?> SendBytesAsync(ApiRequest request, int status, string contentType, byte[]? data, CancellationToken token)
        {
            ArgumentNullException.ThrowIfNull(request);
            request.Http.Response.StatusCode = status;
            request.Http.Response.ContentType = contentType;
            await request.Http.Response.Send(data ?? Array.Empty<byte>(), token).ConfigureAwait(false);
            return null;
        }

        /// <summary>
        /// Send the OpenAI error envelope <c>{error:{message, type, param, code}}</c>.
        /// </summary>
        /// <param name="request">Request; must not be null.</param>
        /// <param name="status">HTTP status, for example 400 or 404.</param>
        /// <param name="type">Error type, for example <c>invalid_request_error</c>.</param>
        /// <param name="message">Message.</param>
        /// <param name="param">Offending parameter, or null.</param>
        /// <param name="code">Error code, or null.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>Always null, for the route to return.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="request"/> is null.</exception>
        public static Task<object?> SendErrorAsync(ApiRequest request, int status, string type, string message, string? param, string? code, CancellationToken token)
        {
            JsonObject body = new JsonObject
            {
                ["error"] = new JsonObject { ["message"] = message, ["type"] = type, ["param"] = param, ["code"] = code }
            };
            return SendJsonAsync(request, status, body, token);
        }
    }
}
