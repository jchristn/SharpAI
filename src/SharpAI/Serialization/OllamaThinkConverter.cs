namespace SharpAI.Serialization
{
    using System;
    using System.Text.Json;
    using System.Text.Json.Serialization;

    /// <summary>
    /// Binds Ollama's <c>think</c> field, which is either a boolean or an effort level string
    /// (<c>"low"</c>, <c>"medium"</c>, <c>"high"</c>). The value is normalized to lower-case text:
    /// <c>"true"</c>, <c>"false"</c>, or the level. On write, <c>"true"</c> and <c>"false"</c> become JSON booleans.
    /// Stateless and thread-safe.
    /// </summary>
    public sealed class OllamaThinkConverter : JsonConverter<string>
    {
        /// <summary>
        /// Read a boolean or string.
        /// </summary>
        /// <param name="reader">Reader.</param>
        /// <param name="typeToConvert">Type to convert.</param>
        /// <param name="options">Serializer options.</param>
        /// <returns>Normalized text, or null.</returns>
        /// <exception cref="JsonException">Thrown for any other JSON type or an unknown level.</exception>
        public override string Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            switch (reader.TokenType)
            {
                case JsonTokenType.Null:
                    return null;
                case JsonTokenType.True:
                    return "true";
                case JsonTokenType.False:
                    return "false";
                case JsonTokenType.String:
                    string value = (reader.GetString() ?? String.Empty).Trim().ToLowerInvariant();
                    if (value.Length == 0) return null;
                    if (value == "true" || value == "false" || value == "low" || value == "medium" || value == "high") return value;
                    throw new JsonException("think must be true, false, \"low\", \"medium\", or \"high\".");
                default:
                    throw new JsonException("think must be a boolean or one of \"low\", \"medium\", \"high\".");
            }
        }

        /// <summary>
        /// Write the value, using JSON booleans for true and false.
        /// </summary>
        /// <param name="writer">Writer.</param>
        /// <param name="value">Value.</param>
        /// <param name="options">Serializer options.</param>
        public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options)
        {
            if (value == null) writer.WriteNullValue();
            else if (value == "true") writer.WriteBooleanValue(true);
            else if (value == "false") writer.WriteBooleanValue(false);
            else writer.WriteStringValue(value);
        }
    }
}
