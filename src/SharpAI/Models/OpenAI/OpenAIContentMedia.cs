namespace SharpAI.Models.OpenAI
{
    using System;

    /// <summary>
    /// An image or audio part taken from an OpenAI chat message's content array.
    /// </summary>
    public class OpenAIContentMedia
    {
        /// <summary>
        /// Part kind: <c>image</c> or <c>audio</c>. Never null.
        /// </summary>
        /// <exception cref="ArgumentException">Thrown for any other value.</exception>
        public string Kind
        {
            get { return _Kind; }
            set
            {
                if (value != "image" && value != "audio") throw new ArgumentException("Kind must be 'image' or 'audio'.", nameof(Kind));
                _Kind = value;
            }
        }

        /// <summary>
        /// Image URL as sent: a <c>data:</c> URL or a remote URL. Null for audio parts.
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

        private string _Kind = "image";

        /// <summary>
        /// Create an empty media part.
        /// </summary>
        public OpenAIContentMedia()
        {
        }
    }
}
