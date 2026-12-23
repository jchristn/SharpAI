namespace SharpAI.Http.Files
{
    using System;
    using System.Globalization;
    using System.IO;
    using System.Text.Json.Nodes;
    using System.Threading;
    using System.Threading.Tasks;
    using SharpAI.Http.Multipart;
    using SharpAI.Prompts;
    using SyslogLogging;
    using WatsonWebserver.Core;

    /// <summary>
    /// OpenAI Files API over a <see cref="FileStore"/>: upload (multipart <c>file</c> and <c>purpose</c>), list, retrieve,
    /// download content, and delete, each within the caller scope the host passes in. Methods write their own response
    /// and return null. Thread-safe.
    /// </summary>
    public sealed class FilesHandler
    {
        #region Public-Members

        /// <summary>
        /// Largest accepted file in bytes. Minimum 1; default 104857600 (100 MiB).
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when below 1.</exception>
        public long MaxUploadBytes
        {
            get { return Interlocked.Read(ref _MaxUploadBytes); }
            set
            {
                if (value < 1) throw new ArgumentOutOfRangeException(nameof(MaxUploadBytes), "MaxUploadBytes must be at least 1.");
                Interlocked.Exchange(ref _MaxUploadBytes, value);
            }
        }

        /// <summary>
        /// The store. Never null.
        /// </summary>
        public FileStore Store
        {
            get { return _Store; }
        }

        #endregion

        #region Private-Members

        // Room for the multipart envelope and small form fields beyond the file itself.
        private const long _FormOverheadBytes = 1048576;
        private readonly FileStore _Store;
        private readonly LoggingModule _Logging;
        private readonly string _Header = "[Files] ";
        private long _MaxUploadBytes = 104857600;

        #endregion

        #region Constructors-and-Factories

        /// <summary>
        /// Create the handler.
        /// </summary>
        /// <param name="store">File store; must not be null.</param>
        /// <param name="logging">Logging; must not be null.</param>
        /// <exception cref="ArgumentNullException">Thrown when an argument is null.</exception>
        public FilesHandler(FileStore store, LoggingModule logging)
        {
            _Store = store ?? throw new ArgumentNullException(nameof(store));
            _Logging = logging ?? throw new ArgumentNullException(nameof(logging));
        }

        #endregion

        #region Public-Methods

        /// <summary>
        /// <c>POST /v1/files</c>.
        /// </summary>
        /// <param name="req">Request; must not be null.</param>
        /// <param name="scope">Caller scope.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>Null; the response is written directly.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="req"/> is null.</exception>
        public async Task<object?> UploadAsync(ApiRequest req, string? scope, CancellationToken token)
        {
            ArgumentNullException.ThrowIfNull(req);
            MultipartForm? form = await MultipartRequest.ReadFormAsync(req, MaxUploadBytes + _FormOverheadBytes, token).ConfigureAwait(false);
            if (form == null) return null;

            string? purpose = form.GetText("purpose")?.Trim();
            if (String.IsNullOrEmpty(purpose)) return await HttpJson.SendErrorAsync(req, 400, "invalid_request_error", "'purpose' is a required field.", "purpose", null, token).ConfigureAwait(false);
            MultipartPart? file = form.Get("file");
            if (file == null || !file.IsFile) return await HttpJson.SendErrorAsync(req, 400, "invalid_request_error", "'file' is a required file field.", "file", null, token).ConfigureAwait(false);
            if (file.Data.Length == 0) return await HttpJson.SendErrorAsync(req, 400, "invalid_request_error", "The uploaded file is empty.", "file", null, token).ConfigureAwait(false);
            if (file.Data.LongLength > MaxUploadBytes) return await TooLarge(req, MaxUploadBytes, token).ConfigureAwait(false);

            StoredFile stored = await _Store.SaveAsync(scope, file.FileName, purpose, GuessContentType(file), file.Data, token).ConfigureAwait(false);
            SharpAI.Logging.JsonLog.Debug(_Logging, _Header + "stored " + stored.Id + " (" + stored.Bytes.ToString(CultureInfo.InvariantCulture) + " bytes, " + stored.ContentType + ")");
            return await HttpJson.SendJsonAsync(req, 200, stored.ToFileObject(), token).ConfigureAwait(false);
        }

        /// <summary>
        /// <c>GET /v1/files</c> with <c>purpose</c>, <c>limit</c> (1 to 10000, default 10000), <c>order</c> (default desc),
        /// and <c>after</c>.
        /// </summary>
        /// <param name="req">Request; must not be null.</param>
        /// <param name="scope">Caller scope.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>Null; the response is written directly.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="req"/> is null.</exception>
        /// <exception cref="ArgumentException">Thrown for invalid query values.</exception>
        public async Task<object?> ListAsync(ApiRequest req, string? scope, CancellationToken token)
        {
            ArgumentNullException.ThrowIfNull(req);
            string? limitText = Query(req, "limit");
            int limit = 10000;
            if (limitText != null && !Int32.TryParse(limitText, NumberStyles.Integer, CultureInfo.InvariantCulture, out limit))
                throw new ArgumentException("'limit' must be an integer between 1 and 10000.");
            StoredFilePage page = _Store.List(scope, Query(req, "purpose"), Query(req, "order"), Query(req, "after"), limit);
            return await HttpJson.SendJsonAsync(req, 200, page.ToListObject(), token).ConfigureAwait(false);
        }

        /// <summary>
        /// <c>GET /v1/files/{id}</c>.
        /// </summary>
        /// <param name="req">Request; must not be null.</param>
        /// <param name="scope">Caller scope.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>Null; the response is written directly.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="req"/> is null.</exception>
        public async Task<object?> RetrieveAsync(ApiRequest req, string? scope, CancellationToken token)
        {
            ArgumentNullException.ThrowIfNull(req);
            string? id = FilesRoutes.GetId(req);
            StoredFile? file = _Store.Get(scope, id);
            if (file == null) return await NotFound(req, id, token).ConfigureAwait(false);
            return await HttpJson.SendJsonAsync(req, 200, file.ToFileObject(), token).ConfigureAwait(false);
        }

        /// <summary>
        /// <c>GET /v1/files/{id}/content</c>: the stored bytes with the stored content type.
        /// </summary>
        /// <param name="req">Request; must not be null.</param>
        /// <param name="scope">Caller scope.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>Null; the response is written directly.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="req"/> is null.</exception>
        public async Task<object?> ContentAsync(ApiRequest req, string? scope, CancellationToken token)
        {
            ArgumentNullException.ThrowIfNull(req);
            string? id = FilesRoutes.GetId(req);
            StoredFile? file = _Store.Get(scope, id);
            byte[]? data = file == null ? null : await _Store.ReadAsync(scope, id, token).ConfigureAwait(false);
            if (file == null || data == null) return await NotFound(req, id, token).ConfigureAwait(false);
            return await HttpJson.SendBytesAsync(req, 200, file.ContentType, data, token).ConfigureAwait(false);
        }

        /// <summary>
        /// <c>DELETE /v1/files/{id}</c>.
        /// </summary>
        /// <param name="req">Request; must not be null.</param>
        /// <param name="scope">Caller scope.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>Null; the response is written directly.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="req"/> is null.</exception>
        public async Task<object?> DeleteAsync(ApiRequest req, string? scope, CancellationToken token)
        {
            ArgumentNullException.ThrowIfNull(req);
            string? id = FilesRoutes.GetId(req);
            if (id == null || !_Store.Delete(scope, id)) return await NotFound(req, id, token).ConfigureAwait(false);
            return await HttpJson.SendJsonAsync(req, 200, new JsonObject { ["id"] = id, ["object"] = "file", ["deleted"] = true }, token).ConfigureAwait(false);
        }

        /// <summary>
        /// The content type to record for an upload: the part's declared type, unless it is missing or generic, in which
        /// case the bytes and then the file extension decide.
        /// </summary>
        /// <param name="part">File part; must not be null.</param>
        /// <returns>The content type. Never null.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="part"/> is null.</exception>
        public static string GuessContentType(MultipartPart part)
        {
            ArgumentNullException.ThrowIfNull(part);
            string? declared = part.ContentType?.Trim();
            if (!String.IsNullOrEmpty(declared) && !declared.StartsWith("application/octet-stream", StringComparison.OrdinalIgnoreCase)) return declared;
            string? sniffed = MediaInput.SniffMediaType(part.Data);
            if (sniffed != null) return sniffed;
            switch (Path.GetExtension(part.FileName ?? String.Empty).ToLowerInvariant())
            {
                case ".txt": case ".log": return "text/plain";
                case ".md": case ".markdown": return "text/markdown";
                case ".csv": return "text/csv";
                case ".tsv": return "text/tab-separated-values";
                case ".json": return "application/json";
                case ".jsonl": return "application/jsonl";
                case ".xml": return "application/xml";
                case ".html": case ".htm": return "text/html";
                case ".yaml": case ".yml": return "application/yaml";
                case ".pdf": return "application/pdf";
                default: return "application/octet-stream";
            }
        }

        #endregion

        #region Private-Methods

        private static string? Query(ApiRequest req, string name)
        {
            string? value = req.Http.Request.Query.Elements?[name];
            return String.IsNullOrEmpty(value) ? null : value;
        }

        private static Task<object?> NotFound(ApiRequest req, string? id, CancellationToken token)
        {
            return HttpJson.SendErrorAsync(req, 404, "invalid_request_error", "No such File object: " + (id ?? String.Empty), "id", null, token);
        }

        private static Task<object?> TooLarge(ApiRequest req, long limit, CancellationToken token)
        {
            return HttpJson.SendErrorAsync(req, 413, "invalid_request_error", "The upload exceeds the maximum size of " + limit.ToString(CultureInfo.InvariantCulture) + " bytes.", "file", "file_too_large", token);
        }

        #endregion
    }
}
