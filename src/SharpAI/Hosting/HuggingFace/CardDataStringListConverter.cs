namespace SharpAI.Hosting
{
    using System;
    using System.Collections.Generic;
    using System.Text.Json;
    using System.Text.Json.Serialization;

    /// <summary>
    /// Reads a Hugging Face model card value that may be written either as a list of strings
    /// or as a single string, such as <c>tags</c> or <c>datasets</c>. A single string yields a one-item list.
    /// Non-string list entries are skipped; objects yield null.
    /// </summary>
    /// <remarks>Stateless and thread safe.</remarks>
    internal class CardDataStringListConverter : JsonConverter<List<string>>
    {
        public override bool HandleNull => true;

        public override List<string> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            switch (reader.TokenType)
            {
                case JsonTokenType.Null:
                    return null;
                case JsonTokenType.String:
                    return new List<string> { reader.GetString() };
                case JsonTokenType.StartArray:
                    List<string> values = new List<string>();
                    while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
                    {
                        if (reader.TokenType == JsonTokenType.String) values.Add(reader.GetString());
                        else reader.Skip();
                    }
                    return values;
                default:
                    reader.Skip();
                    return null;
            }
        }

        public override void Write(Utf8JsonWriter writer, List<string> value, JsonSerializerOptions options)
        {
            if (value == null)
            {
                writer.WriteNullValue();
                return;
            }

            writer.WriteStartArray();
            foreach (string item in value) writer.WriteStringValue(item);
            writer.WriteEndArray();
        }
    }
}
