namespace SharpAI.Operations
{
    using System;
    using System.Collections.Generic;
    using System.IO;

    /// <summary>
    /// Builds Ollama-compatible <c>/api/pull</c> NDJSON progress records from <see cref="ModelPullProgress"/> reports.
    /// Records carry Ollama's <c>status</c>, <c>digest</c>, <c>total</c>, and <c>completed</c> plus SharpAI's
    /// <c>file</c>, <c>downloaded</c>, <c>percent</c>, <c>fileIndex</c>, and <c>fileCount</c>. Thread-safe; stateless.
    /// </summary>
    public static class OllamaPullProgressFormatter
    {
        #region Public-Members

        /// <summary>First status line, before any download begins.</summary>
        public const string PullingManifest = "pulling manifest";

        /// <summary>Closing status line after all files are downloaded and hash-verified.</summary>
        public const string VerifyingDigest = "verifying sha256 digest";

        /// <summary>Closing status line while the model is registered.</summary>
        public const string WritingManifest = "writing manifest";

        /// <summary>Terminal status line.</summary>
        public const string Success = "success";

        #endregion

        #region Public-Methods

        /// <summary>
        /// Ollama download status: <c>pulling &lt;first 12 hex digits of the digest&gt;</c> when the digest is
        /// known, else <c>pulling &lt;file name&gt;</c>.
        /// </summary>
        /// <param name="report">Progress report.</param>
        /// <returns>Status text.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="report"/> is null.</exception>
        public static string PullingStatus(ModelPullProgress report)
        {
            ArgumentNullException.ThrowIfNull(report);
            string digest = report.Digest;
            if (!String.IsNullOrEmpty(digest))
            {
                if (digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)) digest = digest.Substring(7);
                return "pulling " + (digest.Length > 12 ? digest.Substring(0, 12) : digest);
            }
            return "pulling " + (report.FileName ?? Path.GetFileName(report.Path));
        }

        /// <summary>
        /// Build a download progress record. <c>digest</c> is omitted when unknown.
        /// </summary>
        /// <param name="report">Progress report.</param>
        /// <returns>Ordered record suitable for JSON serialization.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="report"/> is null.</exception>
        public static Dictionary<string, object> Downloading(ModelPullProgress report)
        {
            ArgumentNullException.ThrowIfNull(report);
            Dictionary<string, object> ret = new Dictionary<string, object>();
            ret["status"] = PullingStatus(report);
            if (!String.IsNullOrEmpty(report.Digest)) ret["digest"] = report.Digest;
            ret["file"] = report.FileName ?? Path.GetFileName(report.Path);
            ret["completed"] = report.Downloaded;
            ret["downloaded"] = report.Downloaded;
            ret["total"] = report.Total;
            ret["percent"] = report.Fraction;
            ret["fileIndex"] = report.FileIndex;
            ret["fileCount"] = report.FileCount;
            return ret;
        }

        /// <summary>
        /// Build a closing record (<see cref="VerifyingDigest"/>, <see cref="WritingManifest"/>, or <see cref="Success"/>).
        /// </summary>
        /// <param name="status">Status text.</param>
        /// <param name="totalBytes">Total model bytes; reported as completed, downloaded, and total. Minimum 0.</param>
        /// <returns>Ordered record; percent is 1 for <see cref="Success"/>, else 0.99.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="status"/> is null or empty.</exception>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="totalBytes"/> is negative.</exception>
        public static Dictionary<string, object> Closing(string status, long totalBytes)
        {
            if (String.IsNullOrEmpty(status)) throw new ArgumentNullException(nameof(status));
            if (totalBytes < 0) throw new ArgumentOutOfRangeException(nameof(totalBytes));
            Dictionary<string, object> ret = new Dictionary<string, object>();
            ret["status"] = status;
            ret["completed"] = totalBytes;
            ret["downloaded"] = totalBytes;
            ret["total"] = totalBytes;
            ret["percent"] = status == Success ? 1m : 0.99m;
            return ret;
        }

        #endregion
    }
}
