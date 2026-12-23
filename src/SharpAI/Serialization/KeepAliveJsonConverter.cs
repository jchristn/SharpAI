namespace SharpAI.Serialization
{
    using System;
    using System.Globalization;
    using System.Text.Json;
    using System.Text.Json.Serialization;
    using SharpAI.Helpers;

    /// <summary>
    /// JSON converter for Ollama <c>keep_alive</c> values. Reads a JSON number (seconds) or a string (number of
    /// seconds or a Go-style duration such as <c>"5m"</c>) into a validated string, so <c>"keep_alive": 0</c> and
    /// <c>"keep_alive": "5m"</c> both bind. Malformed values raise <see cref="JsonException"/>, which hosts report as
    /// HTTP 400. Use <see cref="KeepAliveParser.Parse"/> to obtain the parsed duration. Thread-safe.
    /// </summary>
    public class KeepAliveJsonConverter : JsonConverter<string>
    {
        #region Public-Members

        /// <summary>
        /// Null values are passed to the converter so they bind as no value.
        /// </summary>
        public override bool HandleNull
        {
            get { return true; }
        }

        #endregion

        #region Public-Methods

        /// <summary>
        /// Read a keep-alive value.
        /// </summary>
        /// <param name="reader">Reader.</param>
        /// <param name="typeToConvert">Type to convert.</param>
        /// <param name="options">Serializer options.</param>
        /// <returns>Validated keep-alive string, or null.</returns>
        /// <exception cref="JsonException">Thrown when the value is not a number, string, or null, or is malformed.</exception>
        public override string Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            string value;
            switch (reader.TokenType)
            {
                case JsonTokenType.Null:
                    return null;
                case JsonTokenType.Number:
                    if (!reader.TryGetDouble(out double seconds)) throw new JsonException("Invalid keep_alive number.");
                    value = seconds.ToString("R", CultureInfo.InvariantCulture);
                    break;
                case JsonTokenType.String:
                    value = reader.GetString();
                    break;
                default:
                    throw new JsonException("keep_alive must be a number of seconds or a duration string.");
            }

            if (!KeepAliveParser.TryParse(value, out TimeSpan? _))
                throw new JsonException("Invalid keep_alive value '" + value + "'. Use a number of seconds or a duration such as \"5m\", \"1h30m\", \"300ms\", \"0\", or \"-1\".");

            return value;
        }

        /// <summary>
        /// Write a keep-alive value as a JSON string.
        /// </summary>
        /// <param name="writer">Writer.</param>
        /// <param name="value">Value; null writes JSON null.</param>
        /// <param name="options">Serializer options.</param>
        public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options)
        {
            if (value == null) writer.WriteNullValue();
            else writer.WriteStringValue(value);
        }

        #endregion
    }
}
