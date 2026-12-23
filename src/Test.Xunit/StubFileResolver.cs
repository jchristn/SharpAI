namespace Test.Xunit
{
    using System;
    using System.Collections.Generic;
    using System.Threading;
    using System.Threading.Tasks;
    using SharpAI.Http;

    /// <summary>In-memory file resolver for file_id input tests.</summary>
    internal sealed class StubFileResolver : IInputFileResolver
    {
        /// <summary>Files by id.</summary>
        public Dictionary<string, InputFileContent> Files { get; } = new Dictionary<string, InputFileContent>(StringComparer.Ordinal);

        /// <summary>Return the file with this id, or null.</summary>
        /// <param name="fileId">File id.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>The file, or null.</returns>
        public Task<InputFileContent?> ResolveAsync(string fileId, CancellationToken token)
        {
            Files.TryGetValue(fileId, out InputFileContent? file);
            return Task.FromResult(file);
        }
    }
}
