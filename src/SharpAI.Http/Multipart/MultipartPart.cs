namespace SharpAI.Http.Multipart
{
    using System;
    using System.Text;

    /// <summary>
    /// One part of a <c>multipart/form-data</c> body: a form field or an uploaded file. Treat as immutable once parsed.
    /// </summary>
    public sealed class MultipartPart
    {
        /// <summary>
        /// Field name from <c>Content-Disposition</c>. Never null.
        /// </summary>
        public string Name
        {
            get { return _Name; }
            set { _Name = value ?? String.Empty; }
        }

        /// <summary>
        /// File name from <c>filename*</c> (RFC 5987) or <c>filename</c>, as sent by the client and never used as a path;
        /// null for ordinary fields.
        /// </summary>
        public string? FileName
        {
            get { return _FileName; }
            set { _FileName = value; }
        }

        /// <summary>
        /// The part's <c>Content-Type</c>, or null when absent.
        /// </summary>
        public string? ContentType
        {
            get { return _ContentType; }
            set { _ContentType = value; }
        }

        /// <summary>
        /// Part body. Never null.
        /// </summary>
        public byte[] Data
        {
            get { return _Data; }
            set { _Data = value ?? Array.Empty<byte>(); }
        }

        /// <summary>
        /// True when the part carries a file name, so it is a file upload.
        /// </summary>
        public bool IsFile
        {
            get { return _FileName != null; }
        }

        private string _Name = String.Empty;
        private string? _FileName;
        private string? _ContentType;
        private byte[] _Data = Array.Empty<byte>();

        /// <summary>
        /// Create an empty part.
        /// </summary>
        public MultipartPart()
        {
        }

        /// <summary>
        /// The body decoded as UTF-8.
        /// </summary>
        /// <returns>Text.</returns>
        public string GetText()
        {
            return Encoding.UTF8.GetString(_Data);
        }
    }
}
