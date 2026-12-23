namespace SharpAI.Http
{
    using System;

    /// <summary>
    /// Bytes and metadata of a file used as model input. Not thread-safe for mutation; treat as immutable once built.
    /// </summary>
    public sealed class InputFileContent
    {
        /// <summary>
        /// File bytes. Never null.
        /// </summary>
        /// <exception cref="ArgumentNullException">Thrown when set to null.</exception>
        public byte[] Data
        {
            get { return _Data; }
            set { _Data = value ?? throw new ArgumentNullException(nameof(Data)); }
        }

        /// <summary>
        /// Declared media type, for example <c>image/png</c>. Never null; defaults to <c>application/octet-stream</c>.
        /// </summary>
        public string MediaType
        {
            get { return _MediaType; }
            set { _MediaType = String.IsNullOrWhiteSpace(value) ? "application/octet-stream" : value.Trim(); }
        }

        /// <summary>
        /// Original file name, used only for display and type detection. Never null; may be empty.
        /// </summary>
        public string Filename
        {
            get { return _Filename; }
            set { _Filename = value ?? String.Empty; }
        }

        private byte[] _Data = Array.Empty<byte>();
        private string _MediaType = "application/octet-stream";
        private string _Filename = String.Empty;

        /// <summary>
        /// Create an empty file content.
        /// </summary>
        public InputFileContent()
        {
        }
    }
}
