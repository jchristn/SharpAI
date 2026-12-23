namespace SharpAI.Helpers
{
    using System;

    /// <summary>
    /// A piece of model output split into visible content and reasoning text. Either part may be empty, never null.
    /// </summary>
    public class ReasoningSegment
    {
        /// <summary>
        /// Visible answer text. Never null.
        /// </summary>
        public string Content
        {
            get { return _Content; }
            set { _Content = value ?? String.Empty; }
        }

        /// <summary>
        /// Reasoning (thinking) text. Never null.
        /// </summary>
        public string Reasoning
        {
            get { return _Reasoning; }
            set { _Reasoning = value ?? String.Empty; }
        }

        /// <summary>
        /// True when both parts are empty.
        /// </summary>
        public bool IsEmpty
        {
            get { return _Content.Length == 0 && _Reasoning.Length == 0; }
        }

        private string _Content = String.Empty;
        private string _Reasoning = String.Empty;

        /// <summary>
        /// Create an empty segment.
        /// </summary>
        public ReasoningSegment()
        {
        }

        /// <summary>
        /// Create a segment.
        /// </summary>
        /// <param name="content">Visible text; null becomes empty.</param>
        /// <param name="reasoning">Reasoning text; null becomes empty.</param>
        public ReasoningSegment(string content, string reasoning)
        {
            Content = content;
            Reasoning = reasoning;
        }
    }
}
