namespace SharpAI.Http.Multipart
{
    using System;
    using System.Collections.Generic;

    /// <summary>
    /// A parsed <c>multipart/form-data</c> body. Field names compare ordinally. Not thread-safe for mutation.
    /// </summary>
    public sealed class MultipartForm
    {
        /// <summary>
        /// Parts in body order. Never null.
        /// </summary>
        public List<MultipartPart> Parts
        {
            get { return _Parts; }
            set { _Parts = value ?? new List<MultipartPart>(); }
        }

        private List<MultipartPart> _Parts = new List<MultipartPart>();

        /// <summary>
        /// Create an empty form.
        /// </summary>
        public MultipartForm()
        {
        }

        /// <summary>
        /// The first part with a name.
        /// </summary>
        /// <param name="name">Field name.</param>
        /// <returns>The part, or null.</returns>
        public MultipartPart? Get(string name)
        {
            foreach (MultipartPart part in _Parts)
            {
                if (String.Equals(part.Name, name, StringComparison.Ordinal)) return part;
            }
            return null;
        }

        /// <summary>
        /// The text of the first non-file part with a name.
        /// </summary>
        /// <param name="name">Field name.</param>
        /// <returns>The text, or null when absent.</returns>
        public string? GetText(string name)
        {
            MultipartPart? part = Get(name);
            return part == null ? null : part.GetText();
        }

        /// <summary>
        /// The texts of every part with a name, for repeated fields such as <c>timestamp_granularities[]</c>.
        /// </summary>
        /// <param name="name">Field name.</param>
        /// <returns>Texts in body order. Never null.</returns>
        public List<string> GetAllText(string name)
        {
            List<string> values = new List<string>();
            foreach (MultipartPart part in _Parts)
            {
                if (String.Equals(part.Name, name, StringComparison.Ordinal)) values.Add(part.GetText());
            }
            return values;
        }
    }
}
