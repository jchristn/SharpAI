namespace SharpAI.Http.Responses
{
    using System;
    using System.Collections.Generic;
    using System.Text;
    using System.Text.Json;
    using System.Text.Json.Nodes;
    using System.Threading;
    using System.Threading.Tasks;
    using SharpAI.Models.OpenAI;
    using SharpAI.Prompts;
    using SharpAI.Tools;

    /// <summary>
    /// Converts normalized Responses items into prompt messages: <c>instructions</c> and system/developer messages become
    /// system turns, <c>function_call</c> items are replayed in the <c>&lt;tool_call&gt;</c> format on the assistant turn,
    /// <c>function_call_output</c> items become <c>&lt;tool_response&gt;</c> user turns naming the tool, reasoning items are
    /// skipped, and compaction items become a summary of the earlier conversation. Stateless and thread-safe.
    /// </summary>
    public static class ResponsesConversation
    {
        /// <summary>
        /// Prefix of the plain-text payload inside SharpAI compaction items (before base64 encoding).
        /// </summary>
        public const string CompactionMarker = "sharpai-compaction:v1\n";

        #region Public-Methods

        /// <summary>
        /// Build prompt messages.
        /// </summary>
        /// <param name="items">Normalized items in conversation order; must not be null.</param>
        /// <param name="instructions">System instructions placed first, or null.</param>
        /// <param name="files">Resolver for <c>file_id</c> parts, or null when the host stores no files.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>Messages. Never null.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="items"/> is null.</exception>
        /// <exception cref="ArgumentException">Thrown for malformed content.</exception>
        /// <exception cref="NotSupportedException">Thrown for unsupported content such as file ids without a resolver.</exception>
        public static async Task<List<ChatMessage>> ToMessagesAsync(JsonArray items, string? instructions, IInputFileResolver? files, CancellationToken token)
        {
            ArgumentNullException.ThrowIfNull(items);
            List<ChatMessage> messages = new List<ChatMessage>();
            Dictionary<string, string> toolNames = new Dictionary<string, string>(StringComparer.Ordinal);
            if (!String.IsNullOrWhiteSpace(instructions)) messages.Add(new ChatMessage { Role = "system", Content = instructions, Timestamp = DateTime.UtcNow });

            foreach (JsonNode? node in items)
            {
                if (node is not JsonObject item) continue;
                string type = ResponsesJson.GetString(item, "type") ?? "message";
                switch (type)
                {
                    case "message":
                        string role = ResponsesJson.GetString(item, "role") ?? "user";
                        if (role == "developer") role = "system";
                        OpenAIMessageContent content = OpenAIContentParser.Parse(ToElement(item["content"]));
                        ChatMessage message = new ChatMessage { Role = role, Content = content.Text ?? String.Empty, Timestamp = DateTime.UtcNow };
                        await ChatMessageBuilder.AddContentAsync(message, content, files, token).ConfigureAwait(false);
                        AddOrMerge(messages, message);
                        break;
                    case "function_call":
                        string name = ResponsesJson.GetString(item, "name") ?? String.Empty;
                        string callId = ResponsesJson.GetString(item, "call_id") ?? String.Empty;
                        if (callId.Length > 0) toolNames[callId] = name;
                        List<ParsedToolCall> calls = new List<ParsedToolCall> { new ParsedToolCall { Name = name, ArgumentsJson = ResponsesJson.GetString(item, "arguments") ?? "{}" } };
                        ChatMessage? previous = messages.Count > 0 ? messages[messages.Count - 1] : null;
                        if (previous != null && previous.Role == "assistant")
                            previous.Content = ToolHistoryRenderer.RenderAssistant(previous.Content, calls);
                        else
                            messages.Add(new ChatMessage { Role = "assistant", Content = ToolHistoryRenderer.RenderAssistant(null, calls), Timestamp = DateTime.UtcNow });
                        break;
                    case "function_call_output":
                        string outputCallId = ResponsesJson.GetString(item, "call_id") ?? String.Empty;
                        toolNames.TryGetValue(outputCallId, out string? toolName);
                        ToolHistoryRenderer.AddResult(messages, toolName, OutputText(item["output"]));
                        break;
                    case "compaction":
                        string? summary = DecodeCompaction(ResponsesJson.GetString(item, "encrypted_content"));
                        if (!String.IsNullOrWhiteSpace(summary))
                            AddOrMerge(messages, new ChatMessage { Role = "system", Content = "Summary of the earlier conversation:\n" + summary, Timestamp = DateTime.UtcNow });
                        break;
                    default:
                        // Reasoning items carry no prompt text for local models; other types were rejected during normalization.
                        break;
                }
            }

            return messages;
        }

        /// <summary>
        /// Render items as a plain transcript ("User: …", "Assistant: …", tool calls and results) for summarization.
        /// Images and audio are shown as placeholders.
        /// </summary>
        /// <param name="items">Normalized items; must not be null.</param>
        /// <param name="instructions">Instructions shown first, or null.</param>
        /// <returns>The transcript.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="items"/> is null.</exception>
        public static string RenderTranscript(JsonArray items, string? instructions)
        {
            ArgumentNullException.ThrowIfNull(items);
            StringBuilder builder = new StringBuilder();
            if (!String.IsNullOrWhiteSpace(instructions)) builder.Append("Instructions: ").Append(instructions.Trim()).Append("\n\n");
            foreach (JsonNode? node in items)
            {
                if (node is not JsonObject item) continue;
                string type = ResponsesJson.GetString(item, "type") ?? "message";
                switch (type)
                {
                    case "message":
                        string role = ResponsesJson.GetString(item, "role") ?? "user";
                        string label = role == "assistant" ? "Assistant" : role == "user" ? "User" : "System";
                        builder.Append(label).Append(": ").Append(TranscriptContent(item["content"]).Trim()).Append("\n\n");
                        break;
                    case "function_call":
                        builder.Append("Assistant called tool ").Append(ResponsesJson.GetString(item, "name")).Append(" with ")
                            .Append(ResponsesJson.GetString(item, "arguments") ?? "{}").Append("\n\n");
                        break;
                    case "function_call_output":
                        builder.Append("Tool result: ").Append(OutputText(item["output"]).Trim()).Append("\n\n");
                        break;
                    case "compaction":
                        string? summary = DecodeCompaction(ResponsesJson.GetString(item, "encrypted_content"));
                        if (!String.IsNullOrWhiteSpace(summary)) builder.Append("Earlier summary: ").Append(summary.Trim()).Append("\n\n");
                        break;
                    default:
                        break;
                }
            }
            return builder.ToString().TrimEnd();
        }

        /// <summary>
        /// Encode a conversation summary as the opaque <c>encrypted_content</c> of a compaction item.
        /// </summary>
        /// <param name="summary">Summary text; null is treated as empty.</param>
        /// <returns>Base64 text.</returns>
        public static string EncodeCompaction(string? summary)
        {
            return Convert.ToBase64String(Encoding.UTF8.GetBytes(CompactionMarker + (summary ?? String.Empty)));
        }

        /// <summary>
        /// Decode a compaction item's content produced by <see cref="EncodeCompaction"/>.
        /// </summary>
        /// <param name="content">Base64 content; null returns null.</param>
        /// <returns>The summary, or null when the content was not produced by SharpAI (for example another provider's encrypted state).</returns>
        public static string? DecodeCompaction(string? content)
        {
            if (String.IsNullOrWhiteSpace(content)) return null;
            try
            {
                string text = Encoding.UTF8.GetString(Convert.FromBase64String(content.Trim()));
                return text.StartsWith(CompactionMarker, StringComparison.Ordinal) ? text.Substring(CompactionMarker.Length) : null;
            }
            catch (FormatException)
            {
                return null;
            }
        }

        #endregion

        #region Private-Methods

        // Consecutive system turns are merged so templates that allow one system message still render.
        private static void AddOrMerge(List<ChatMessage> messages, ChatMessage message)
        {
            if (message.Role == "system" && messages.Count > 0)
            {
                ChatMessage last = messages[messages.Count - 1];
                if (last.Role == "system" && (message.Media == null || message.Media.Count == 0))
                {
                    last.Content = (last.Content ?? String.Empty).TrimEnd() + "\n\n" + message.Content;
                    return;
                }
            }
            messages.Add(message);
        }

        private static object? ToElement(JsonNode? node)
        {
            if (node == null) return null;
            using JsonDocument document = JsonDocument.Parse(node.ToJsonString());
            return document.RootElement.Clone();
        }

        private static string TranscriptContent(JsonNode? content)
        {
            if (content is JsonValue value && value.TryGetValue(out string? text)) return text ?? String.Empty;
            if (content is not JsonArray parts) return String.Empty;
            StringBuilder builder = new StringBuilder();
            foreach (JsonNode? node in parts)
            {
                if (node is not JsonObject part) continue;
                string type = ResponsesJson.GetString(part, "type") ?? String.Empty;
                string piece = type switch
                {
                    "input_text" or "output_text" or "text" => ResponsesJson.GetString(part, "text") ?? String.Empty,
                    "refusal" => ResponsesJson.GetString(part, "refusal") ?? String.Empty,
                    "input_image" or "image_url" => "[image]",
                    "input_audio" => "[audio]",
                    "input_file" or "file" => "[file " + (ResponsesJson.GetString(part, "filename") ?? ResponsesJson.GetString(part, "file_id") ?? String.Empty) + "]",
                    _ => String.Empty
                };
                if (piece.Length == 0) continue;
                if (builder.Length > 0) builder.Append(' ');
                builder.Append(piece);
            }
            return builder.ToString();
        }

        private static string OutputText(JsonNode? output)
        {
            if (output == null) return String.Empty;
            if (output is JsonValue value && value.TryGetValue(out string? text)) return text ?? String.Empty;
            if (output is JsonArray parts)
            {
                StringBuilder builder = new StringBuilder();
                foreach (JsonNode? part in parts)
                {
                    if (part is JsonObject obj && obj["text"] is JsonValue partText && partText.TryGetValue(out string? s) && !String.IsNullOrEmpty(s))
                    {
                        if (builder.Length > 0) builder.Append('\n');
                        builder.Append(s);
                    }
                }
                return builder.ToString();
            }
            return output.ToJsonString();
        }

        #endregion
    }
}
