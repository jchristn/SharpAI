namespace SharpAI.Models.OpenAI
{
    using System;

    /// <summary>
    /// An image, audio, or file part taken from an OpenAI chat message's content array.
    /// </summary>
    public class OpenAIContentMedia
    {
        /// <summary>
        /// Part kind: <c>image</c>, <c>audio</c>, or <c>file</c>. Never null.
        /// </summary>
        /// <exception cref="ArgumentException">Thrown for any other value.</exception>
        public string Kind
        {
            get { return _Kind; }
            set
            {
                if (value != "image" && value != "audio" && value != "file") throw new ArgumentException("Kind must be 'image', 'audio', or 'file'.", nameof(Kind));
                _Kind = value;
            }
        }

        /// <summary>
        /// Image URL as sent: a <c>data:</c> URL or a remote URL. Null for audio parts and for images sent by file id.
        /// </summary>
        public string Url { get; set; } = null;

        /// <summary>
        /// Base64 audio data. Null for image parts.
        /// </summary>
        public string Data { get; set; } = null;

        /// <summary>
        /// Audio format as sent (for example <c>wav</c> or <c>mp3</c>). Null when not given.
        /// </summary>
        public string Format { get; set; } = null;

        /// <summary>
        /// Uploaded file id (<c>file-...</c>) for an image or file part that references a stored file. Null otherwise.
        /// </summary>
        public string FileId { get; set; } = null;

        /// <summary>
        /// Inline file content for a file part: base64 or a <c>data:</c> URL. Null when the part references a file id.
        /// </summary>
        public string FileData { get; set; } = null;

        /// <summary>
        /// File name sent with a file part. Null when not given.
        /// </summary>
        public string Filename { get; set; } = null;

        /// <summary>
        /// Remote file URL sent with a file part (<c>file_url</c>). Null when not given.
        /// </summary>
        public string FileUrl { get; set; } = null;

        private string _Kind = "image";

        /// <summary>
        /// Create an empty media part.
        /// </summary>
        public OpenAIContentMedia()
        {
        }
    }
}
