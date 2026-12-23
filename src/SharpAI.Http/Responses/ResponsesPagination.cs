namespace SharpAI.Http.Responses
{
    using System;
    using System.Collections.Generic;
    using System.Text.Json.Nodes;

    /// <summary>
    /// Cursor pagination over item lists, as used by <c>GET /v1/responses/{id}/input_items</c>: items are ordered
    /// oldest-first for <c>asc</c> or newest-first for <c>desc</c>, then <c>after</c> and <c>before</c> (item ids) bound
    /// the page exclusively. Stateless and thread-safe.
    /// </summary>
    public static class ResponsesPagination
    {
        /// <summary>
        /// Default page size.
        /// </summary>
        public const int DefaultLimit = 20;

        /// <summary>
        /// Maximum page size.
        /// </summary>
        public const int MaxLimit = 100;

        /// <summary>
        /// Return one page.
        /// </summary>
        /// <param name="items">Items oldest-first; must not be null.</param>
        /// <param name="limit">Page size, 1 to 100.</param>
        /// <param name="order"><c>asc</c> or <c>desc</c>; null means <c>desc</c>.</param>
        /// <param name="after">Return items after this id in the chosen order, or null.</param>
        /// <param name="before">Return items before this id in the chosen order, or null.</param>
        /// <returns>The page.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="items"/> is null.</exception>
        /// <exception cref="ArgumentException">Thrown for an invalid limit, order, or cursor id.</exception>
        public static ResponsesItemPage Page(JsonArray items, int limit, string? order, string? after, string? before)
        {
            ArgumentNullException.ThrowIfNull(items);
            if (limit < 1 || limit > MaxLimit) throw new ArgumentException("'limit' must be between 1 and " + MaxLimit + ".");
            string direction = String.IsNullOrEmpty(order) ? "desc" : order;
            if (direction != "asc" && direction != "desc") throw new ArgumentException("'order' must be 'asc' or 'desc'.");

            List<JsonNode?> ordered = new List<JsonNode?>();
            foreach (JsonNode? item in items) ordered.Add(item);
            if (direction == "desc") ordered.Reverse();

            int start = 0;
            int end = ordered.Count;
            if (!String.IsNullOrEmpty(after))
            {
                int index = IndexOf(ordered, after);
                if (index < 0) throw new ArgumentException("'after' does not name an item in this list.");
                start = index + 1;
            }
            if (!String.IsNullOrEmpty(before))
            {
                int index = IndexOf(ordered, before);
                if (index < 0) throw new ArgumentException("'before' does not name an item in this list.");
                end = index;
            }

            ResponsesItemPage page = new ResponsesItemPage();
            JsonArray data = new JsonArray();
            for (int i = start; i < end && data.Count < limit; i++) data.Add(ordered[i]?.DeepClone());
            page.Data = data;
            page.HasMore = start + data.Count < end;
            return page;
        }

        private static int IndexOf(List<JsonNode?> items, string id)
        {
            for (int i = 0; i < items.Count; i++)
            {
                if (items[i] is JsonObject obj && obj["id"] is JsonValue value && value.TryGetValue(out string? text) && text == id) return i;
            }
            return -1;
        }
    }
}
