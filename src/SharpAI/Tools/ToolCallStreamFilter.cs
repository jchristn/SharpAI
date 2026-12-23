namespace SharpAI.Tools
{
    using System;
    using System.Text;

    /// <summary>
    /// Lets ordinary content stream token by token while tools are available, and captures the part of the output
    /// that is a tool call so it can be parsed once generation ends. Capture starts at a <c>&lt;tool_call&gt;</c> tag, or
    /// at the start of output when the first non-whitespace character opens a bare JSON object or array. Text that
    /// could be the start of a tag is held back until the next token decides it. One instance per generation; not
    /// thread-safe.
    /// </summary>
    public class ToolCallStreamFilter
    {
        /// <summary>
        /// True once a possible tool call has been seen; later output is captured, not released.
        /// </summary>
        public bool Capturing
        {
            get { return _Capturing; }
        }

        /// <summary>
        /// The captured text, starting at the tool-call tag or JSON. Empty when nothing was captured.
        /// </summary>
        public string Captured
        {
            get { return _Captured.ToString(); }
        }

        private const string _Tag = "<tool_call>";
        private readonly StringBuilder _Pending = new StringBuilder();
        private readonly StringBuilder _Captured = new StringBuilder();
        private bool _Capturing;
        private bool _Released;

        /// <summary>
        /// Create a filter.
        /// </summary>
        public ToolCallStreamFilter()
        {
        }

        /// <summary>
        /// Process the next piece of content.
        /// </summary>
        /// <param name="text">Content text; null is treated as empty.</param>
        /// <returns>Text that can be sent to the client now; may be empty.</returns>
        public string Process(string text)
        {
            if (String.IsNullOrEmpty(text)) return String.Empty;
            if (_Capturing)
            {
                _Captured.Append(text);
                return String.Empty;
            }

            _Pending.Append(text);
            string pending = _Pending.ToString();

            if (!_Released)
            {
                string trimmed = pending.TrimStart();
                if (trimmed.Length == 0) return String.Empty;
                if (trimmed[0] == '{' || trimmed[0] == '[')
                {
                    StartCapture(trimmed);
                    return String.Empty;
                }
            }

            int index = pending.IndexOf(_Tag, StringComparison.Ordinal);
            if (index >= 0)
            {
                string before = pending.Substring(0, index);
                StartCapture(pending.Substring(index));
                return Release(before);
            }

            int hold = PartialTagLength(pending);
            if (!_Released && hold == pending.Length) return String.Empty;
            string ready = pending.Substring(0, pending.Length - hold);
            _Pending.Clear();
            if (hold > 0) _Pending.Append(pending.Substring(pending.Length - hold));
            return Release(ready);
        }

        /// <summary>
        /// Release held-back text that turned out not to be a tag. Call once at the end of generation; the captured
        /// text, if any, is left in <see cref="Captured"/>.
        /// </summary>
        /// <returns>Remaining releasable text; may be empty.</returns>
        public string Flush()
        {
            if (_Capturing) return String.Empty;
            string pending = _Pending.ToString();
            _Pending.Clear();
            return Release(pending);
        }

        private void StartCapture(string text)
        {
            _Capturing = true;
            _Pending.Clear();
            _Captured.Append(text);
        }

        private string Release(string text)
        {
            if (text.Length == 0) return text;
            if (!_Released)
            {
                text = text.TrimStart();
                if (text.Length == 0) return text;
            }
            _Released = true;
            return text;
        }

        private static int PartialTagLength(string text)
        {
            int max = Math.Min(_Tag.Length - 1, text.Length);
            for (int length = max; length > 0; length--)
            {
                if (String.CompareOrdinal(text, text.Length - length, _Tag, 0, length) == 0) return length;
            }
            return 0;
        }
    }
}
