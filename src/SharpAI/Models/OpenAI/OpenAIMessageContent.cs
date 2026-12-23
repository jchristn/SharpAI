namespace SharpAI.Models.OpenAI
{
    using System;
    using System.Collections.Generic;

    /// <summary>
    /// The text and media of one OpenAI chat message, after its <c>content</c> (a string or an array of parts) is parsed.
    /// </summary>
    public class OpenAIMessageContent
    {
        /// <summary>
        /// Text of the message; text parts are joined with newlines. Never null.
        /// </summary>
        public string Text
        {
            get { return _Text; }
            set { _Text = value ?? String.Empty; }
        }

        /// <summary>
        /// Image and audio parts in order. Never null.
        /// </summary>
        public List<OpenAIContentMedia> Media
        {
            get { return _Media; }
            set { _Media = value ?? new List<OpenAIContentMedia>(); }
        }

        private string _Text = String.Empty;
        private List<OpenAIContentMedia> _Media = new List<OpenAIContentMedia>();

        /// <summary>
        /// Create empty content.
        /// </summary>
        public OpenAIMessageContent()
        {
        }
    }
}
