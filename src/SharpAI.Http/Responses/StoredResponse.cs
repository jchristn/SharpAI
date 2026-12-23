namespace SharpAI.Http.Responses
{
    using System;
    using System.Text.Json.Nodes;

    /// <summary>
    /// One stored response: the response object, its own input items, and the conversation that preceded them, so
    /// <c>previous_response_id</c> can continue it. <see cref="ResponseStore"/> keeps private copies; values read from
    /// the store are copies too, so callers may modify them.
    /// </summary>
    public sealed class StoredResponse
    {
        /// <summary>
        /// Response id (<c>resp_…</c>). Never null.
        /// </summary>
        /// <exception cref="ArgumentException">Thrown when set to null or empty.</exception>
        public string Id
        {
            get { return _Id; }
            set
            {
                if (String.IsNullOrEmpty(value)) throw new ArgumentException("Id is required.", nameof(Id));
                _Id = value;
            }
        }

        /// <summary>
        /// Caller scope (for example a tenant id); responses are visible only within their scope. Never null; may be empty.
        /// </summary>
        public string Scope
        {
            get { return _Scope; }
            set { _Scope = value ?? String.Empty; }
        }

        /// <summary>
        /// When the response was stored, UTC.
        /// </summary>
        public DateTime CreatedUtc
        {
            get { return _CreatedUtc; }
            set { _CreatedUtc = DateTime.SpecifyKind(value, DateTimeKind.Utc); }
        }

        /// <summary>
        /// The response object. Never null.
        /// </summary>
        /// <exception cref="ArgumentNullException">Thrown when set to null.</exception>
        public JsonObject Response
        {
            get { return _Response; }
            set { _Response = value ?? throw new ArgumentNullException(nameof(Response)); }
        }

        /// <summary>
        /// This request's normalized input items. Never null.
        /// </summary>
        /// <exception cref="ArgumentNullException">Thrown when set to null.</exception>
        public JsonArray InputItems
        {
            get { return _InputItems; }
            set { _InputItems = value ?? throw new ArgumentNullException(nameof(InputItems)); }
        }

        /// <summary>
        /// Items of the conversation before this request (earlier inputs and outputs reached through
        /// <c>previous_response_id</c>). Never null.
        /// </summary>
        /// <exception cref="ArgumentNullException">Thrown when set to null.</exception>
        public JsonArray ContextItems
        {
            get { return _ContextItems; }
            set { _ContextItems = value ?? throw new ArgumentNullException(nameof(ContextItems)); }
        }

        /// <summary>
        /// Approximate size of the entry in bytes (UTF-16 characters of its JSON times two), used for the store's byte
        /// budget. Computed by <see cref="ResponseStore"/>.
        /// </summary>
        public long ApproximateBytes
        {
            get { return _ApproximateBytes; }
            set { _ApproximateBytes = Math.Max(0, value); }
        }

        private string _Id = "resp_unset";
        private string _Scope = String.Empty;
        private DateTime _CreatedUtc = DateTime.UtcNow;
        private JsonObject _Response = new JsonObject();
        private JsonArray _InputItems = new JsonArray();
        private JsonArray _ContextItems = new JsonArray();
        private long _ApproximateBytes;

        /// <summary>
        /// Create an empty entry.
        /// </summary>
        public StoredResponse()
        {
        }

        /// <summary>
        /// The items a continuation starts from: context, then input, then the response's output.
        /// </summary>
        /// <returns>A new array of copies. Never null.</returns>
        public JsonArray ConversationItems()
        {
            JsonArray items = new JsonArray();
            foreach (JsonNode? item in _ContextItems) items.Add(item?.DeepClone());
            foreach (JsonNode? item in _InputItems) items.Add(item?.DeepClone());
            if (_Response["output"] is JsonArray output)
            {
                foreach (JsonNode? item in output) items.Add(item?.DeepClone());
            }
            return items;
        }

        /// <summary>
        /// Deep copy.
        /// </summary>
        /// <returns>A copy sharing no JSON nodes with this entry.</returns>
        public StoredResponse Clone()
        {
            return new StoredResponse
            {
                Id = _Id,
                Scope = _Scope,
                CreatedUtc = _CreatedUtc,
                Response = (JsonObject)_Response.DeepClone(),
                InputItems = (JsonArray)_InputItems.DeepClone(),
                ContextItems = (JsonArray)_ContextItems.DeepClone(),
                ApproximateBytes = _ApproximateBytes
            };
        }
    }
}
