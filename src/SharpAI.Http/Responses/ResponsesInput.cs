namespace SharpAI.Http.Responses
{
    using System;
    using System.Text.Json;
    using System.Text.Json.Nodes;

    /// <summary>
    /// Normalizes Responses API <c>input</c> into a list of typed items with ids: a string becomes one user message,
    /// items with a <c>role</c> but no <c>type</c> become messages, message string content becomes content parts, and
    /// object arguments become JSON strings. Stateless and thread-safe.
    /// </summary>
    public static class ResponsesInput
    {
        /// <summary>
        /// Normalize input.
        /// </summary>
        /// <param name="input">The <c>input</c> value: a string, an array of items, or null (no input).</param>
        /// <returns>A new array of normalized item objects. Never null.</returns>
        /// <exception cref="ArgumentException">Thrown for a malformed item.</exception>
        public static JsonArray Normalize(JsonNode? input)
        {
            JsonArray result = new JsonArray();
            if (input == null) return result;
            if (input is JsonValue value && value.TryGetValue(out string? text))
            {
                result.Add(Message("user", new JsonArray { Part("input_text", text ?? String.Empty) }, null));
                return result;
            }
            if (input is not JsonArray items) throw new ArgumentException("'input' must be a string or an array of input items.");

            for (int i = 0; i < items.Count; i++)
            {
                if (items[i] is not JsonObject item) throw new ArgumentException("input[" + i + "] must be an object.");
                result.Add(NormalizeItem(item, i));
            }
            return result;
        }

        private static JsonObject NormalizeItem(JsonObject source, int index)
        {
            JsonObject item = (JsonObject)source.DeepClone();
            string? type = ResponsesJson.GetString(item, "type");
            if (type == null && item["role"] != null) type = "message";
            if (type == null) throw new ArgumentException("input[" + index + "] needs a 'type' or a 'role'.");
            item["type"] = type;

            switch (type)
            {
                case "message":
                    string? role = ResponsesJson.GetString(item, "role");
                    if (role != "user" && role != "assistant" && role != "system" && role != "developer")
                        throw new ArgumentException("input[" + index + "].role must be user, assistant, system, or developer.");
                    JsonNode? content = item["content"];
                    if (content is JsonValue contentValue && contentValue.TryGetValue(out string? contentText))
                        item["content"] = new JsonArray { Part(role == "assistant" ? "output_text" : "input_text", contentText ?? String.Empty) };
                    else if (content == null)
                        item["content"] = new JsonArray();
                    else if (content is not JsonArray)
                        throw new ArgumentException("input[" + index + "].content must be a string or an array of content parts.");
                    EnsureId(item, "msg");
                    break;
                case "function_call":
                    if (String.IsNullOrEmpty(ResponsesJson.GetString(item, "call_id"))) throw new ArgumentException("input[" + index + "] function_call needs a 'call_id'.");
                    if (String.IsNullOrEmpty(ResponsesJson.GetString(item, "name"))) throw new ArgumentException("input[" + index + "] function_call needs a 'name'.");
                    JsonNode? arguments = item["arguments"];
                    if (arguments == null) item["arguments"] = "{}";
                    else if (arguments.GetValueKind() != JsonValueKind.String) item["arguments"] = ResponsesJson.Serialize(arguments);
                    EnsureId(item, "fc");
                    break;
                case "function_call_output":
                    if (String.IsNullOrEmpty(ResponsesJson.GetString(item, "call_id"))) throw new ArgumentException("input[" + index + "] function_call_output needs a 'call_id'.");
                    JsonNode? output = item["output"];
                    if (output == null) item["output"] = String.Empty;
                    else if (output.GetValueKind() != JsonValueKind.String && output is not JsonArray) item["output"] = ResponsesJson.Serialize(output);
                    EnsureId(item, "fco");
                    break;
                case "reasoning":
                case "compaction":
                    EnsureId(item, type == "reasoning" ? "rs" : "cmp");
                    break;
                case "item_reference":
                    throw new NotSupportedException("input[" + index + "]: item_reference is not supported. Use previous_response_id or send the items themselves.");
                default:
                    throw new ArgumentException("input[" + index + "]: item type '" + type + "' is not supported. Supported: message, function_call, function_call_output, reasoning, compaction.");
            }
            return item;
        }

        private static void EnsureId(JsonObject item, string prefix)
        {
            JsonNode? id = item["id"];
            if (id is JsonValue value && value.TryGetValue(out string? text) && !String.IsNullOrEmpty(text)) return;
            item["id"] = ResponsesIds.New(prefix);
        }

        private static JsonObject Message(string role, JsonArray content, string? id)
        {
            return new JsonObject
            {
                ["id"] = id ?? ResponsesIds.New("msg"),
                ["type"] = "message",
                ["role"] = role,
                ["content"] = content
            };
        }

        private static JsonObject Part(string type, string text)
        {
            JsonObject part = new JsonObject { ["type"] = type, ["text"] = text };
            if (type == "output_text") part["annotations"] = new JsonArray();
            return part;
        }
    }
}
