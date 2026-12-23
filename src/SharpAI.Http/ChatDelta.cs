namespace SharpAI.Http
{
    using System;

    /// <summary>
    /// Text released by <see cref="ChatStreamProcessor"/> for one step: answer content and reasoning. Never null.
    /// </summary>
    public sealed class ChatDelta
    {
        /// <summary>
        /// Answer text to send now. Never null.
        /// </summary>
        public string Content
        {
            get { return _Content; }
            set { _Content = value ?? String.Empty; }
        }

        /// <summary>
        /// Reasoning text to send now. Never null.
        /// </summary>
        public string Reasoning
        {
            get { return _Reasoning; }
            set { _Reasoning = value ?? String.Empty; }
        }

        /// <summary>
        /// True when there is nothing to send.
        /// </summary>
        public bool IsEmpty
        {
            get { return _Content.Length == 0 && _Reasoning.Length == 0; }
        }

        /// <summary>
        /// True for the delta released by <see cref="ChatStreamProcessor.Finish"/> (the last one for a choice).
        /// </summary>
        public bool IsFinal
        {
            get { return _IsFinal; }
            set { _IsFinal = value; }
        }

        private bool _IsFinal;
        private string _Content = String.Empty;
        private string _Reasoning = String.Empty;

        /// <summary>
        /// Create a delta.
        /// </summary>
        /// <param name="content">Answer text; null becomes empty.</param>
        /// <param name="reasoning">Reasoning text; null becomes empty.</param>
        public ChatDelta(string? content, string? reasoning)
        {
            _Content = content ?? String.Empty;
            _Reasoning = reasoning ?? String.Empty;
        }
    }
}
