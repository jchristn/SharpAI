namespace SharpAI.Http.Files
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Security.Cryptography;
    using System.Text;
    using System.Text.Json;
    using System.Text.RegularExpressions;
    using System.Threading;
    using System.Threading.Tasks;

    /// <summary>
    /// Disk storage for uploaded files: one directory per caller scope (for example a tenant id) under a root directory,
    /// holding <c>&lt;id&gt;.bin</c> (the bytes) and <c>&lt;id&gt;.json</c> (a <see cref="StoredFile"/> sidecar). Paths
    /// are built only from server-generated ids and sanitized scope names, never from client file names, so a client
    /// cannot escape the root or reach another scope. Thread-safe: files are written to a temporary name and moved into
    /// place, and concurrent deletes are tolerated.
    /// </summary>
    public sealed class FileStore
    {
        #region Public-Members

        /// <summary>
        /// Absolute root directory. Never null.
        /// </summary>
        public string RootDirectory
        {
            get { return _Root; }
        }

        #endregion

        #region Private-Members

        private static readonly Regex _IdPattern = new Regex("^file-[0-9a-f]{32}$", RegexOptions.CultureInvariant);
        private static readonly Regex _ScopePattern = new Regex("^[A-Za-z0-9_-]{1,64}$", RegexOptions.CultureInvariant);
        private static readonly JsonSerializerOptions _Json = new JsonSerializerOptions { WriteIndented = true };
        private readonly string _Root;

        #endregion

        #region Constructors-and-Factories

        /// <summary>
        /// Create a store rooted at a directory, creating it when missing.
        /// </summary>
        /// <param name="rootDirectory">Root directory; relative paths resolve against the current directory.</param>
        /// <exception cref="ArgumentException">Thrown when <paramref name="rootDirectory"/> is null or empty.</exception>
        /// <exception cref="IOException">Thrown when the directory cannot be created.</exception>
        public FileStore(string rootDirectory)
        {
            if (String.IsNullOrWhiteSpace(rootDirectory)) throw new ArgumentException("A root directory is required.", nameof(rootDirectory));
            _Root = Path.GetFullPath(rootDirectory);
            Directory.CreateDirectory(_Root);
        }

        #endregion

        #region Public-Methods

        /// <summary>
        /// True when an id has the form this store issues (<c>file-</c> plus 32 lowercase hex characters).
        /// </summary>
        /// <param name="id">Id; null returns false.</param>
        /// <returns>True when well formed.</returns>
        public static bool IsValidId(string? id)
        {
            return id != null && _IdPattern.IsMatch(id);
        }

        /// <summary>
        /// Reduce a client file name to a safe display name: the last path segment, without control characters, at most
        /// 255 characters; <c>upload</c> when nothing remains.
        /// </summary>
        /// <param name="filename">Client file name; null allowed.</param>
        /// <returns>The display name.</returns>
        public static string SanitizeFilename(string? filename)
        {
            string name = filename ?? String.Empty;
            int slash = Math.Max(name.LastIndexOf('/'), name.LastIndexOf('\\'));
            if (slash >= 0) name = name.Substring(slash + 1);
            StringBuilder builder = new StringBuilder();
            foreach (char c in name)
            {
                if (!Char.IsControl(c)) builder.Append(c);
            }
            name = builder.ToString().Trim();
            if (name == "." || name == "..") name = String.Empty;
            if (name.Length > 255) name = name.Substring(name.Length - 255);
            return name.Length == 0 ? "upload" : name;
        }

        /// <summary>
        /// Store a file.
        /// </summary>
        /// <param name="scope">Caller scope; null or empty uses the shared default scope.</param>
        /// <param name="filename">Client file name (sanitized for display).</param>
        /// <param name="purpose">Purpose; must not be empty.</param>
        /// <param name="contentType">Content type, or null.</param>
        /// <param name="data">Bytes; must not be null.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>The stored metadata.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="data"/> is null.</exception>
        /// <exception cref="ArgumentException">Thrown when <paramref name="purpose"/> is empty.</exception>
        public async Task<StoredFile> SaveAsync(string? scope, string? filename, string purpose, string? contentType, byte[] data, CancellationToken token)
        {
            ArgumentNullException.ThrowIfNull(data);
            if (String.IsNullOrWhiteSpace(purpose)) throw new ArgumentException("'purpose' is required.", nameof(purpose));
            string directory = ScopeDirectory(scope);
            Directory.CreateDirectory(directory);

            StoredFile file = new StoredFile
            {
                Id = "file-" + Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant(),
                Filename = SanitizeFilename(filename),
                Purpose = purpose.Trim(),
                ContentType = contentType ?? String.Empty,
                Bytes = data.LongLength,
                CreatedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds()
            };

            string dataPath = Path.Combine(directory, file.Id + ".bin");
            string metaPath = Path.Combine(directory, file.Id + ".json");
            await WriteAtomicAsync(dataPath, data, token).ConfigureAwait(false);
            await WriteAtomicAsync(metaPath, JsonSerializer.SerializeToUtf8Bytes(file, _Json), token).ConfigureAwait(false);
            return file;
        }

        /// <summary>
        /// Read a file's metadata.
        /// </summary>
        /// <param name="scope">Caller scope.</param>
        /// <param name="id">File id; malformed ids return null.</param>
        /// <returns>The metadata, or null when unknown in this scope.</returns>
        public StoredFile? Get(string? scope, string? id)
        {
            if (!IsValidId(id)) return null;
            return ReadMetadata(Path.Combine(ScopeDirectory(scope), id + ".json"));
        }

        /// <summary>
        /// Read a file's bytes.
        /// </summary>
        /// <param name="scope">Caller scope.</param>
        /// <param name="id">File id; malformed ids return null.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>The bytes, or null when unknown in this scope.</returns>
        public async Task<byte[]?> ReadAsync(string? scope, string? id, CancellationToken token)
        {
            if (!IsValidId(id) || Get(scope, id) == null) return null;
            try
            {
                return await File.ReadAllBytesAsync(Path.Combine(ScopeDirectory(scope), id + ".bin"), token).ConfigureAwait(false);
            }
            catch (FileNotFoundException)
            {
                return null;
            }
            catch (DirectoryNotFoundException)
            {
                return null;
            }
        }

        /// <summary>
        /// Delete a file.
        /// </summary>
        /// <param name="scope">Caller scope.</param>
        /// <param name="id">File id; malformed ids return false.</param>
        /// <returns>True when the file existed and was removed.</returns>
        public bool Delete(string? scope, string? id)
        {
            if (!IsValidId(id)) return false;
            string directory = ScopeDirectory(scope);
            string metaPath = Path.Combine(directory, id + ".json");
            if (!File.Exists(metaPath)) return false;
            TryDelete(metaPath);
            TryDelete(Path.Combine(directory, id + ".bin"));
            return true;
        }

        /// <summary>
        /// List files in a scope.
        /// </summary>
        /// <param name="scope">Caller scope.</param>
        /// <param name="purpose">Only files with this purpose, or null for all.</param>
        /// <param name="order"><c>asc</c> or <c>desc</c> by creation time; null means <c>desc</c>.</param>
        /// <param name="after">Start after this file id, or null.</param>
        /// <param name="limit">Page size, 1 to 10000.</param>
        /// <returns>The page.</returns>
        /// <exception cref="ArgumentException">Thrown for an invalid order or limit.</exception>
        public StoredFilePage List(string? scope, string? purpose, string? order, string? after, int limit)
        {
            if (limit < 1 || limit > 10000) throw new ArgumentException("'limit' must be between 1 and 10000.");
            string direction = String.IsNullOrEmpty(order) ? "desc" : order;
            if (direction != "asc" && direction != "desc") throw new ArgumentException("'order' must be 'asc' or 'desc'.");

            List<StoredFile> files = new List<StoredFile>();
            string directory = ScopeDirectory(scope);
            if (Directory.Exists(directory))
            {
                foreach (string path in Directory.EnumerateFiles(directory, "file-*.json"))
                {
                    StoredFile? file = ReadMetadata(path);
                    if (file == null || !IsValidId(file.Id)) continue;
                    if (!String.IsNullOrEmpty(purpose) && !String.Equals(file.Purpose, purpose, StringComparison.Ordinal)) continue;
                    files.Add(file);
                }
            }

            IEnumerable<StoredFile> sorted = direction == "asc"
                ? files.OrderBy(f => f.CreatedAt).ThenBy(f => f.Id, StringComparer.Ordinal)
                : files.OrderByDescending(f => f.CreatedAt).ThenByDescending(f => f.Id, StringComparer.Ordinal);
            List<StoredFile> ordered = sorted.ToList();
            int start = 0;
            if (!String.IsNullOrEmpty(after))
            {
                int index = ordered.FindIndex(f => f.Id == after);
                start = index < 0 ? ordered.Count : index + 1;
            }
            StoredFilePage page = new StoredFilePage { Files = ordered.Skip(start).Take(limit).ToList() };
            page.HasMore = start + page.Files.Count < ordered.Count;
            return page;
        }

        #endregion

        #region Private-Methods

        private string ScopeDirectory(string? scope)
        {
            string name;
            if (String.IsNullOrEmpty(scope)) name = "default";
            else if (_ScopePattern.IsMatch(scope)) name = scope;
            else name = "s-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(scope))).ToLowerInvariant().Substring(0, 32);
            string full = Path.GetFullPath(Path.Combine(_Root, name));
            string rootWithSeparator = _Root.EndsWith(Path.DirectorySeparatorChar) ? _Root : _Root + Path.DirectorySeparatorChar;
            if (!full.StartsWith(rootWithSeparator, StringComparison.Ordinal)) throw new InvalidOperationException("Scope directory escaped the file store root.");
            return full;
        }

        private static StoredFile? ReadMetadata(string path)
        {
            try
            {
                byte[] json = File.ReadAllBytes(path);
                return JsonSerializer.Deserialize<StoredFile>(json);
            }
            catch (FileNotFoundException)
            {
                return null;
            }
            catch (DirectoryNotFoundException)
            {
                return null;
            }
            catch (JsonException)
            {
                return null;
            }
        }

        private static async Task WriteAtomicAsync(string path, byte[] data, CancellationToken token)
        {
            string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                await File.WriteAllBytesAsync(temporary, data, token).ConfigureAwait(false);
                File.Move(temporary, path, true);
            }
            finally
            {
                TryDelete(temporary);
            }
        }

        private static void TryDelete(string path)
        {
            try
            {
                if (File.Exists(path)) File.Delete(path);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        #endregion
    }
}
