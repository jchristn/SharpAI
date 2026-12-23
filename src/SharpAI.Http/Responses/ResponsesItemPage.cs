namespace SharpAI.Http.Responses
{
    using System;
    using System.Text.Json.Nodes;

    /// <summary>
    /// One page of input items, as returned by <see cref="ResponsesPagination.Page"/>. Treat as immutable.
    /// </summary>
    public sealed class ResponsesItemPage
    {
        /// <summary>
        /// Items on the page. Never null.
        /// </summary>
        public JsonArray Data
        {
            get { return _Data; }
            set { _Data = value ?? new JsonArray(); }
        }

        /// <summary>
        /// True when more items follow in the requested order.
        /// </summary>
        public bool HasMore
        {
            get { return _HasMore; }
            set { _HasMore = value; }
        }

        private JsonArray _Data = new JsonArray();
        private bool _HasMore;

        /// <summary>
        /// Create an empty page.
        /// </summary>
        public ResponsesItemPage()
        {
        }

        /// <summary>
        /// Build the list object <c>{object:"list", data, first_id, last_id, has_more}</c>.
        /// </summary>
        /// <returns>The list object.</returns>
        public JsonObject ToListObject()
        {
            string? first = _Data.Count > 0 ? (_Data[0] as JsonObject)?["id"]?.GetValue<string>() : null;
            string? last = _Data.Count > 0 ? (_Data[_Data.Count - 1] as JsonObject)?["id"]?.GetValue<string>() : null;
            return new JsonObject
            {
                ["object"] = "list",
                ["data"] = _Data.DeepClone(),
                ["first_id"] = first,
                ["last_id"] = last,
                ["has_more"] = _HasMore
            };
        }
    }
}
