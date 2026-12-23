namespace SharpAI.Tools
{
    using System;
    using System.Collections.Generic;
    using System.Text;
    using System.Text.Json;
    using SharpAI.Prompts;

    /// <summary>
    /// Renders earlier tool-calling turns back into prompt text so multi-turn tool conversations keep their context.
    /// Assistant tool calls are replayed in the same <c>&lt;tool_call&gt;</c> format the model was told to use, and tool
    /// results become user turns wrapped in <c>&lt;tool_response&gt;</c> tags (every chat template accepts user turns,
    /// while many family templates drop a <c>tool</c> role). Stateless and thread-safe.
    /// </summary>
    public static class ToolHistoryRenderer
    {
        /// <summary>
        /// Render an assistant turn that made tool calls.
        /// </summary>
        /// <param name="content">Any visible text the assistant sent with the calls; may be null.</param>
        /// <param name="calls">The calls; null or empty renders only the content.</param>
        /// <returns>The prompt text for the turn.</returns>
        public static string RenderAssistant(string content, IReadOnlyList<ParsedToolCall> calls)
        {
            StringBuilder builder = new StringBuilder();
            if (!String.IsNullOrWhiteSpace(content)) builder.Append(content.Trim());
            if (calls == null) return builder.ToString();

            foreach (ParsedToolCall call in calls)
            {
                if (call == null || String.IsNullOrEmpty(call.Name)) continue;
                if (builder.Length > 0) builder.Append('\n');
                builder.Append("<tool_call>{\"name\": ");
                builder.Append(JsonSerializer.Serialize(call.Name));
                builder.Append(", \"arguments\": ");
                builder.Append(NormalizeArguments(call.ArgumentsJson));
                builder.Append("}</tool_call>");
            }

            return builder.ToString();
        }

        /// <summary>
        /// Render a tool result.
        /// </summary>
        /// <param name="toolName">Name of the tool that produced the result; may be null when unknown.</param>
        /// <param name="content">The result text; null is treated as empty.</param>
        /// <returns>The result wrapped in <c>&lt;tool_response&gt;</c> tags.</returns>
        public static string RenderResult(string toolName, string content)
        {
            StringBuilder builder = new StringBuilder();
            builder.Append("<tool_response>\n");
            if (!String.IsNullOrEmpty(toolName))
            {
                builder.Append("{\"name\": ");
                builder.Append(JsonSerializer.Serialize(toolName));
                builder.Append(", \"content\": ");
                builder.Append(JsonSerializer.Serialize(content ?? String.Empty));
                builder.Append('}');
            }
            else
            {
                builder.Append(content ?? String.Empty);
            }
            builder.Append("\n</tool_response>");
            return builder.ToString();
        }

        /// <summary>
        /// Add a tool result to a message list, merging it into the previous message when that message is also a tool
        /// result, so consecutive results form one user turn.
        /// </summary>
        /// <param name="messages">Messages being built; must not be null.</param>
        /// <param name="toolName">Tool name; may be null.</param>
        /// <param name="content">Result text.</param>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="messages"/> is null.</exception>
        public static void AddResult(List<ChatMessage> messages, string toolName, string content)
        {
            ArgumentNullException.ThrowIfNull(messages);
            string rendered = RenderResult(toolName, content);
            if (messages.Count > 0)
            {
                ChatMessage last = messages[messages.Count - 1];
                if (String.Equals(last.Role, "user", StringComparison.OrdinalIgnoreCase)
                    && last.Content != null
                    && last.Content.EndsWith("</tool_response>", StringComparison.Ordinal))
                {
                    last.Content = last.Content + "\n" + rendered;
                    return;
                }
            }

            messages.Add(new ChatMessage { Role = "user", Content = rendered, Timestamp = DateTime.UtcNow });
        }

        private static string NormalizeArguments(string argumentsJson)
        {
            if (String.IsNullOrWhiteSpace(argumentsJson)) return "{}";
            try
            {
                using (JsonDocument document = JsonDocument.Parse(argumentsJson))
                {
                    return document.RootElement.GetRawText();
                }
            }
            catch (JsonException)
            {
                return JsonSerializer.Serialize(argumentsJson);
            }
        }
    }
}
