namespace SharpAI.Http
{
    using System.Threading;
    using System.Threading.Tasks;

    /// <summary>
    /// Host-supplied lookup for uploaded files referenced by id (<c>file-...</c>) in chat and Responses inputs. An
    /// instance is bound to one caller scope (for example a tenant), so it can only return that scope's files.
    /// Implementations must be safe for concurrent use.
    /// </summary>
    public interface IInputFileResolver
    {
        /// <summary>
        /// Return the stored file, or null when the id is unknown in this scope.
        /// </summary>
        /// <param name="fileId">File id as sent by the client; may be malformed.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>The file content, or null when not found.</returns>
        Task<InputFileContent?> ResolveAsync(string fileId, CancellationToken token);
    }
}
