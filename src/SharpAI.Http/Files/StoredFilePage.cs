namespace SharpAI.Http.Files
{
    using System.Collections.Generic;
    using System.Text.Json.Nodes;

    /// <summary>
    /// One page of files from <see cref="FileStore.List"/>. Treat as immutable.
    /// </summary>
    public sealed class StoredFilePage
    {
        /// <summary>
        /// Files on the page. Never null.
        /// </summary>
        public List<StoredFile> Files
        {
            get { return _Files; }
            set { _Files = value ?? new List<StoredFile>(); }
        }

        /// <summary>
        /// True when more files follow.
        /// </summary>
        public bool HasMore
        {
            get { return _HasMore; }
            set { _HasMore = value; }
        }

        private List<StoredFile> _Files = new List<StoredFile>();
        private bool _HasMore;

        /// <summary>
        /// Create an empty page.
        /// </summary>
        public StoredFilePage()
        {
        }

        /// <summary>
        /// Build the list object <c>{object:"list", data, first_id, last_id, has_more}</c>.
        /// </summary>
        /// <returns>The list object.</returns>
        public JsonObject ToListObject()
        {
            JsonArray data = new JsonArray();
            foreach (StoredFile file in _Files) data.Add(file.ToFileObject());
            return new JsonObject
            {
                ["object"] = "list",
                ["data"] = data,
                ["first_id"] = _Files.Count > 0 ? _Files[0].Id : null,
                ["last_id"] = _Files.Count > 0 ? _Files[_Files.Count - 1].Id : null,
                ["has_more"] = _HasMore
            };
        }
    }
}
