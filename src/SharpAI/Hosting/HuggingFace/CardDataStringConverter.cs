namespace SharpAI.Hosting
{
    using System;
    using System.Text.Json;
    using System.Text.Json.Serialization;

    /// <summary>
    /// Reads a Hugging Face model card value that may be written either as a single string
    /// or as a list of strings, such as <c>base_model</c>. A list yields its first string entry.
    /// Numbers and booleans yield their text; objects yield null.
    /// </summary>
    /// <remarks>Stateless and thread safe.</remarks>
    internal class CardDataStringConverter : JsonConverter<string>
    {
        public override bool HandleNull => true;

        public override string Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            switch (reader.TokenType)
            {
                case JsonTokenType.Null:
                    return null;
                case JsonTokenType.String:
                    return reader.GetString();
                case JsonTokenType.Number:
                case JsonTokenType.True:
                case JsonTokenType.False:
                    using (JsonDocument scalar = JsonDocument.ParseValue(ref reader))
                    {
                        return scalar.RootElement.GetRawText();
                    }
                case JsonTokenType.StartArray:
                    string first = null;
                    while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
                    {
                        if (reader.TokenType == JsonTokenType.String)
                        {
                            if (first == null) first = reader.GetString();
                        }
                        else
                        {
                            reader.Skip();
                        }
                    }
                    return first;
                default:
                    reader.Skip();
                    return null;
            }
        }

        public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options)
        {
            if (value == null) writer.WriteNullValue();
            else writer.WriteStringValue(value);
        }
    }
}
