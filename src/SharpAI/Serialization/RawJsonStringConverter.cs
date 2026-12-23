namespace SharpAI.Serialization
{
    using System;
    using System.Text.Json;
    using System.Text.Json.Serialization;

    /// <summary>
    /// Binds a string property that clients may send either as a JSON string or as a JSON object/array
    /// (for example Ollama tool-call <c>arguments</c> or a <c>format</c> schema). Objects and arrays are kept as
    /// their raw JSON text. On write, text that is a JSON object or array is emitted as raw JSON; any other
    /// value is written as a JSON string. Stateless and thread-safe.
    /// </summary>
    public sealed class RawJsonStringConverter : JsonConverter<string>
    {
        /// <summary>
        /// Read a string, number, boolean, object, or array as text. Null stays null.
        /// </summary>
        /// <param name="reader">Reader.</param>
        /// <param name="typeToConvert">Type to convert.</param>
        /// <param name="options">Serializer options.</param>
        /// <returns>The text, or null.</returns>
        public override string Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            switch (reader.TokenType)
            {
                case JsonTokenType.Null:
                    return null;
                case JsonTokenType.String:
                    return reader.GetString();
                case JsonTokenType.StartObject:
                case JsonTokenType.StartArray:
                    using (JsonDocument document = JsonDocument.ParseValue(ref reader))
                    {
                        return document.RootElement.GetRawText();
                    }
                case JsonTokenType.True:
                    return "true";
                case JsonTokenType.False:
                    return "false";
                case JsonTokenType.Number:
                    using (JsonDocument document = JsonDocument.ParseValue(ref reader))
                    {
                        return document.RootElement.GetRawText();
                    }
                default:
                    throw new JsonException("Expected a string, object, or array.");
            }
        }

        /// <summary>
        /// Write JSON object or array text as raw JSON and anything else as a string.
        /// </summary>
        /// <param name="writer">Writer.</param>
        /// <param name="value">Value.</param>
        /// <param name="options">Serializer options.</param>
        public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options)
        {
            if (value == null)
            {
                writer.WriteNullValue();
                return;
            }

            string trimmed = value.TrimStart();
            if (trimmed.StartsWith("{", StringComparison.Ordinal) || trimmed.StartsWith("[", StringComparison.Ordinal))
            {
                try
                {
                    using (JsonDocument document = JsonDocument.Parse(value))
                    {
                        document.RootElement.WriteTo(writer);
                        return;
                    }
                }
                catch (JsonException)
                {
                    // Not valid JSON; fall through and write it as a string.
                }
            }

            writer.WriteStringValue(value);
        }
    }
}
