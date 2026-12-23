namespace SharpAI.Http.Audio
{
    using System;
    using System.Text.RegularExpressions;

    /// <summary>
    /// Removes the framing a chat-tuned audio model tends to add around a transcript: leading phrases such as
    /// "The speaker says:", "Here is the transcription:", or "Translation:", and quotation marks wrapping the whole
    /// text. Control characters are dropped, and a transcript that is one passage repeated back to back (a common
    /// small-model loop) collapses to a single copy. Stateless and thread-safe.
    /// </summary>
    public static class TranscriptCleaner
    {
        private static readonly Regex _Preamble = new Regex(
            @"^\s*(?:(?:sure|okay|ok|certainly)[,!.]?\s+)?"
            + @"(?:"
            + @"here(?:'s|\s+is)\s+(?:the\s+|a\s+)?(?:exact\s+|english\s+|full\s+)?(?:transcription|transcript|translation|text)(?:\s+of\s+(?:the|this)\s+(?:audio|speech|recording|clip))?(?:\s+in\s+english)?"
            + @"|(?:the\s+)?(?:english\s+)?(?:transcription|transcript|translation)(?:\s+of\s+(?:the|this)\s+(?:audio|speech|recording|clip))?(?:\s+(?:is|reads))?"
            + @"|(?:in\s+(?:the|this)\s+(?:audio|recording|clip),?\s+)?(?:the\s+)?(?:speaker|person|man|woman|voice|narrator|audio|recording)(?:\s+in\s+the\s+(?:audio|recording))?\s+(?:says|said|is\s+saying|states|stated|asks|asked)(?:\s+that)?(?:\s+in\s+english)?"
            + @"|speaker(?:\s*\d+)?"
            + @")\s*(?::|,|-|\u2013|\u2014)?\s*",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private const string _Openers = "\"'\u201C\u2018\u00AB";
        private const string _Closers = "\"'\u201D\u2019\u00BB";

        /// <summary>
        /// Clean a transcript.
        /// </summary>
        /// <param name="text">Model output; null returns empty.</param>
        /// <returns>The transcript. Never null.</returns>
        public static string Clean(string? text)
        {
            if (String.IsNullOrWhiteSpace(text)) return String.Empty;
            string result = StripControl(text).Trim();
            Match match = _Preamble.Match(result);
            if (match.Success && match.Length > 0 && match.Length < result.Length) result = result.Substring(match.Length).Trim();
            return CollapseRepeats(Unquote(result));
        }

        /// <summary>
        /// Collapse a text made of one passage repeated two or more times (separated only by whitespace) to one copy.
        /// </summary>
        /// <param name="text">Text; null returns empty.</param>
        /// <returns>The text. Never null.</returns>
        public static string CollapseRepeats(string? text)
        {
            if (String.IsNullOrWhiteSpace(text)) return String.Empty;
            string[] words = text.Split(new char[] { ' ', '\n', '\r', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            for (int size = 1; size <= words.Length / 2; size++)
            {
                if (words.Length % size != 0) continue;
                bool repeated = true;
                for (int i = size; i < words.Length && repeated; i++)
                {
                    if (!String.Equals(words[i], words[i % size], StringComparison.Ordinal)) repeated = false;
                }
                // Single words repeated ("no no") are ordinary speech; require a passage of at least three words.
                if (repeated && size >= 3) return String.Join(" ", words, 0, size);
            }
            return text.Trim();
        }

        private static string StripControl(string text)
        {
            System.Text.StringBuilder builder = new System.Text.StringBuilder(text.Length);
            foreach (char c in text)
            {
                if (!Char.IsControl(c) || c == '\n' || c == '\t') builder.Append(c);
            }
            return builder.ToString();
        }

        private static string Unquote(string text)
        {
            if (text.Length < 2) return text;
            int opener = _Openers.IndexOf(text[0]);
            if (opener < 0) return text;

            // Find the closing quote, allowing sentence punctuation after it: "Hello there." or "Hello there".
            int end = text.Length - 1;
            string trailing = String.Empty;
            while (end > 0 && (text[end] == '.' || text[end] == '!' || text[end] == '?'))
            {
                trailing = text[end] + trailing;
                end--;
            }
            if (end <= 0 || _Closers.IndexOf(text[end]) < 0) return text;
            string inner = text.Substring(1, end - 1).Trim();
            if (inner.Length == 0) return text;

            // A quote character inside means the outer marks may not wrap the whole text; keep it as is.
            foreach (char c in inner)
            {
                if (c == text[0] || c == text[end]) return text;
            }
            if (trailing.Length > 0 && !EndsWithSentencePunctuation(inner)) inner += trailing;
            return inner;
        }

        private static bool EndsWithSentencePunctuation(string text)
        {
            char last = text[text.Length - 1];
            return last == '.' || last == '!' || last == '?';
        }
    }
}
