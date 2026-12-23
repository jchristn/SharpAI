namespace SharpAI.Http.Responses
{
    using System;
    using System.Text.Json;
    using System.Text.Json.Nodes;

    /// <summary>
    /// Typed reads from Responses API JSON with OpenAI-style validation messages, plus serialization that keeps explicit
    /// nulls (the wire format reports absent values such as <c>error</c> and <c>incomplete_details</c> as null). Stateless
    /// and thread-safe.
    /// </summary>
    public static class ResponsesJson
    {
        private static readonly JsonSerializerOptions _Compact = new JsonSerializerOptions { WriteIndented = false, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

        /// <summary>
        /// Serialize a node compactly, keeping explicit nulls.
        /// </summary>
        /// <param name="node">Node, or null for the JSON literal null.</param>
        /// <returns>JSON text.</returns>
        public static string Serialize(JsonNode? node)
        {
            return node == null ? "null" : node.ToJsonString(_Compact);
        }

        /// <summary>
        /// Read an optional string.
        /// </summary>
        /// <param name="source">Object; must not be null.</param>
        /// <param name="name">Property name.</param>
        /// <returns>The value, or null when absent or null.</returns>
        /// <exception cref="ArgumentException">Thrown when present but not a string.</exception>
        public static string? GetString(JsonObject source, string name)
        {
            ArgumentNullException.ThrowIfNull(source);
            JsonNode? node = source[name];
            if (node == null) return null;
            if (node is JsonValue value && value.TryGetValue(out string? text)) return text;
            throw new ArgumentException("'" + name + "' must be a string.");
        }

        /// <summary>
        /// Read an optional boolean.
        /// </summary>
        /// <param name="source">Object; must not be null.</param>
        /// <param name="name">Property name.</param>
        /// <returns>The value, or null when absent or null.</returns>
        /// <exception cref="ArgumentException">Thrown when present but not a boolean.</exception>
        public static bool? GetBool(JsonObject source, string name)
        {
            ArgumentNullException.ThrowIfNull(source);
            JsonNode? node = source[name];
            if (node == null) return null;
            if (node.GetValueKind() == JsonValueKind.True) return true;
            if (node.GetValueKind() == JsonValueKind.False) return false;
            throw new ArgumentException("'" + name + "' must be a boolean.");
        }

        /// <summary>
        /// Read an optional integer.
        /// </summary>
        /// <param name="source">Object; must not be null.</param>
        /// <param name="name">Property name.</param>
        /// <returns>The value, or null when absent or null.</returns>
        /// <exception cref="ArgumentException">Thrown when present but not an integer.</exception>
        public static int? GetInt(JsonObject source, string name)
        {
            ArgumentNullException.ThrowIfNull(source);
            JsonNode? node = source[name];
            if (node == null) return null;
            if (node is JsonValue value)
            {
                if (value.TryGetValue(out int number)) return number;
                if (value.TryGetValue(out double real) && Math.Abs(real - Math.Round(real)) < 1e-9 && real >= Int32.MinValue && real <= Int32.MaxValue) return (int)real;
            }
            throw new ArgumentException("'" + name + "' must be an integer.");
        }

        /// <summary>
        /// Read an optional number.
        /// </summary>
        /// <param name="source">Object; must not be null.</param>
        /// <param name="name">Property name.</param>
        /// <returns>The value, or null when absent or null.</returns>
        /// <exception cref="ArgumentException">Thrown when present but not a number.</exception>
        public static float? GetFloat(JsonObject source, string name)
        {
            ArgumentNullException.ThrowIfNull(source);
            JsonNode? node = source[name];
            if (node == null) return null;
            if (node is JsonValue value && value.TryGetValue(out double number)) return (float)number;
            throw new ArgumentException("'" + name + "' must be a number.");
        }

        /// <summary>
        /// Read an optional object.
        /// </summary>
        /// <param name="source">Object; must not be null.</param>
        /// <param name="name">Property name.</param>
        /// <returns>The value, or null when absent or null.</returns>
        /// <exception cref="ArgumentException">Thrown when present but not an object.</exception>
        public static JsonObject? GetObject(JsonObject source, string name)
        {
            ArgumentNullException.ThrowIfNull(source);
            JsonNode? node = source[name];
            if (node == null) return null;
            if (node is JsonObject obj) return obj;
            throw new ArgumentException("'" + name + "' must be an object.");
        }

        /// <summary>
        /// Read an optional array.
        /// </summary>
        /// <param name="source">Object; must not be null.</param>
        /// <param name="name">Property name.</param>
        /// <returns>The value, or null when absent or null.</returns>
        /// <exception cref="ArgumentException">Thrown when present but not an array.</exception>
        public static JsonArray? GetArray(JsonObject source, string name)
        {
            ArgumentNullException.ThrowIfNull(source);
            JsonNode? node = source[name];
            if (node == null) return null;
            if (node is JsonArray array) return array;
            throw new ArgumentException("'" + name + "' must be an array.");
        }

        /// <summary>
        /// Parse a JSON object body.
        /// </summary>
        /// <param name="body">Body text; null or empty is rejected.</param>
        /// <returns>The object.</returns>
        /// <exception cref="ArgumentException">Thrown when the body is empty, not JSON, or not an object.</exception>
        public static JsonObject ParseObject(string? body)
        {
            if (String.IsNullOrWhiteSpace(body)) throw new ArgumentException("A JSON request body is required.");
            JsonNode? node;
            try { node = JsonNode.Parse(body); }
            catch (JsonException ex) { throw new ArgumentException("The request body is not valid JSON: " + ex.Message, ex); }
            if (node is JsonObject obj) return obj;
            throw new ArgumentException("The request body must be a JSON object.");
        }
    }
}
