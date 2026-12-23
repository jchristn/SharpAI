namespace SharpAI.Models.OpenAI
{
    using System;
    using System.Collections.Generic;
    using System.Text;
    using System.Text.Json;

    /// <summary>
    /// Parses OpenAI chat message <c>content</c>, which is a string, null, or an array of parts: <c>text</c>,
    /// <c>image_url</c>, <c>input_audio</c>, and <c>file</c> (Chat Completions), plus <c>input_text</c>, <c>input_image</c>,
    /// <c>input_file</c>, and <c>output_text</c> (Responses style). File and file-id parts are returned as media for the
    /// caller to resolve. Stateless and thread-safe.
    /// </summary>
    public static class OpenAIContentParser
    {
        /// <summary>
        /// Parse message content.
        /// </summary>
        /// <param name="content">The deserialized content: null, a string, a <see cref="JsonElement"/>, or any object
        /// that serializes to a string or an array of parts.</param>
        /// <returns>The parsed content. Never null.</returns>
        /// <exception cref="ArgumentException">Thrown for an unsupported part type or a malformed part.</exception>
        public static OpenAIMessageContent Parse(object content)
        {
            OpenAIMessageContent result = new OpenAIMessageContent();
            if (content == null) return result;
            if (content is string text)
            {
                result.Text = text;
                return result;
            }

            JsonElement element = content is JsonElement json ? json : JsonSerializer.SerializeToElement(content);
            if (element.ValueKind == JsonValueKind.Null || element.ValueKind == JsonValueKind.Undefined) return result;
            if (element.ValueKind == JsonValueKind.String)
            {
                result.Text = element.GetString();
                return result;
            }
            if (element.ValueKind != JsonValueKind.Array)
                throw new ArgumentException("Message content must be a string or an array of content parts.");

            StringBuilder builder = new StringBuilder();
            foreach (JsonElement part in element.EnumerateArray())
            {
                if (part.ValueKind == JsonValueKind.String)
                {
                    Append(builder, part.GetString());
                    continue;
                }
                if (part.ValueKind != JsonValueKind.Object || !part.TryGetProperty("type", out JsonElement typeElement) || typeElement.ValueKind != JsonValueKind.String)
                    throw new ArgumentException("Each content part must be an object with a 'type'.");

                string type = typeElement.GetString();
                switch (type)
                {
                    case "text":
                    case "input_text":
                    case "output_text":
                        Append(builder, ReadString(part, "text"));
                        break;
                    case "image_url":
                    case "input_image":
                        string imageFileId = ReadString(part, "file_id");
                        if (!String.IsNullOrEmpty(imageFileId) && !part.TryGetProperty("image_url", out JsonElement _))
                            result.Media.Add(new OpenAIContentMedia { Kind = "image", FileId = imageFileId });
                        else
                            result.Media.Add(new OpenAIContentMedia { Kind = "image", Url = ReadImageUrl(part) });
                        break;
                    case "file":
                    case "input_file":
                        result.Media.Add(ReadFile(part, type));
                        break;
                    case "input_audio":
                        if (!part.TryGetProperty("input_audio", out JsonElement audio) || audio.ValueKind != JsonValueKind.Object)
                            throw new ArgumentException("An input_audio part needs an 'input_audio' object with 'data' and 'format'.");
                        string data = ReadString(audio, "data");
                        if (String.IsNullOrEmpty(data)) throw new ArgumentException("An input_audio part needs base64 'data'.");
                        result.Media.Add(new OpenAIContentMedia { Kind = "audio", Data = data, Format = ReadString(audio, "format") });
                        break;
                    case "refusal":
                        Append(builder, ReadString(part, "refusal"));
                        break;
                    default:
                        throw new ArgumentException("Content part type '" + type + "' is not supported. Supported types: text, image_url, input_audio, file (and input_text, input_image, input_file, output_text).");
                }
            }

            result.Text = builder.ToString();
            return result;
        }

        private static void Append(StringBuilder builder, string text)
        {
            if (String.IsNullOrEmpty(text)) return;
            if (builder.Length > 0) builder.Append('\n');
            builder.Append(text);
        }

        private static string ReadString(JsonElement element, string name)
        {
            if (element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String) return value.GetString();
            return null;
        }

        // Chat Completions nests the fields in a 'file' object; Responses puts them on the part itself.
        private static OpenAIContentMedia ReadFile(JsonElement part, string type)
        {
            JsonElement source = part;
            if (type == "file")
            {
                if (!part.TryGetProperty("file", out source) || source.ValueKind != JsonValueKind.Object)
                    throw new ArgumentException("A file part needs a 'file' object with 'file_id' or 'file_data'.");
            }

            OpenAIContentMedia media = new OpenAIContentMedia
            {
                Kind = "file",
                FileId = ReadString(source, "file_id"),
                FileData = ReadString(source, "file_data"),
                Filename = ReadString(source, "filename"),
                FileUrl = ReadString(source, "file_url")
            };
            if (String.IsNullOrEmpty(media.FileId) && String.IsNullOrEmpty(media.FileData) && String.IsNullOrEmpty(media.FileUrl))
                throw new ArgumentException("A " + type + " part needs 'file_id' or 'file_data'.");
            return media;
        }

        private static string ReadImageUrl(JsonElement part)
        {
            if (part.TryGetProperty("image_url", out JsonElement image))
            {
                if (image.ValueKind == JsonValueKind.String && !String.IsNullOrEmpty(image.GetString())) return image.GetString();
                if (image.ValueKind == JsonValueKind.Object)
                {
                    string url = ReadString(image, "url");
                    if (!String.IsNullOrEmpty(url)) return url;
                }
            }
            throw new ArgumentException("An image part needs an image URL (image_url.url), such as a data:image/png;base64,... URL.");
        }
    }
}
