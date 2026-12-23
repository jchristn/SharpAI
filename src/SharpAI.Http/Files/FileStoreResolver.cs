namespace SharpAI.Http.Files
{
    using System;
    using System.Threading;
    using System.Threading.Tasks;

    /// <summary>
    /// Resolves <c>file_id</c> inputs from a <see cref="FileStore"/> within one caller scope, so a caller can only use
    /// its own uploads. Thread-safe.
    /// </summary>
    public sealed class FileStoreResolver : IInputFileResolver
    {
        private readonly FileStore _Store;
        private readonly string? _Scope;

        /// <summary>
        /// Create a resolver.
        /// </summary>
        /// <param name="store">File store; must not be null.</param>
        /// <param name="scope">Caller scope; null uses the default scope.</param>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="store"/> is null.</exception>
        public FileStoreResolver(FileStore store, string? scope)
        {
            _Store = store ?? throw new ArgumentNullException(nameof(store));
            _Scope = scope;
        }

        /// <inheritdoc/>
        public async Task<InputFileContent?> ResolveAsync(string fileId, CancellationToken token)
        {
            StoredFile? file = _Store.Get(_Scope, fileId);
            if (file == null) return null;
            byte[]? data = await _Store.ReadAsync(_Scope, fileId, token).ConfigureAwait(false);
            if (data == null) return null;
            return new InputFileContent { Data = data, MediaType = file.ContentType, Filename = file.Filename };
        }
    }
}
