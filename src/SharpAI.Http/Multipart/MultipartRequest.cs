namespace SharpAI.Http.Multipart
{
    using System;
    using System.Threading;
    using System.Threading.Tasks;
    using WatsonWebserver.Core;

    /// <summary>
    /// Reads <c>multipart/form-data</c> request bodies for the upload endpoints, enforcing a size limit before and while
    /// reading. Stateless and thread-safe.
    /// </summary>
    public static class MultipartRequest
    {
        /// <summary>
        /// Read and parse a multipart request body with a size limit, answering 411, 413, or 400 itself on failure.
        /// </summary>
        /// <param name="req">Request; must not be null.</param>
        /// <param name="maxBytes">Largest accepted body.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>The form, or null after an error response was sent.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="req"/> is null.</exception>
        public static async Task<MultipartForm?> ReadFormAsync(ApiRequest req, long maxBytes, CancellationToken token)
        {
            ArgumentNullException.ThrowIfNull(req);
            if (!MultipartFormParser.IsMultipart(req.Http.Request.ContentType))
            {
                await HttpJson.SendErrorAsync(req, 400, "invalid_request_error", "The request must be multipart/form-data.", null, null, token).ConfigureAwait(false);
                return null;
            }
            if (req.Http.Request.ChunkedTransfer)
            {
                await HttpJson.SendErrorAsync(req, 411, "invalid_request_error", "Send uploads with a Content-Length header; chunked uploads are not accepted.", null, null, token).ConfigureAwait(false);
                return null;
            }
            if (req.Http.Request.ContentLength > maxBytes)
            {
                await TooLarge(req, maxBytes, token).ConfigureAwait(false);
                return null;
            }
            try
            {
                byte[] body = req.Http.Request.DataAsBytes ?? Array.Empty<byte>();
                return MultipartFormParser.Parse(body, req.Http.Request.ContentType, maxBytes);
            }
            catch (MultipartTooLargeException ex)
            {
                await TooLarge(req, ex.LimitBytes, token).ConfigureAwait(false);
                return null;
            }
            catch (FormatException ex)
            {
                await HttpJson.SendErrorAsync(req, 400, "invalid_request_error", ex.Message, null, null, token).ConfigureAwait(false);
                return null;
            }
        }

        private static Task<object?> TooLarge(ApiRequest req, long limit, CancellationToken token)
        {
            return HttpJson.SendErrorAsync(req, 413, "invalid_request_error", "The upload exceeds the maximum size of " + limit.ToString(System.Globalization.CultureInfo.InvariantCulture) + " bytes.", "file", "file_too_large", token);
        }
    }
}
