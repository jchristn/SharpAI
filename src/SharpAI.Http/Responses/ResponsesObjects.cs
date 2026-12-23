namespace SharpAI.Http.Responses
{
    using System;
    using System.Text.Json.Nodes;

    /// <summary>
    /// Builds Responses API wire objects with OpenAI's field names: the response object, usage, and deletion
    /// confirmations. Stateless and thread-safe.
    /// </summary>
    public static class ResponsesObjects
    {
        /// <summary>
        /// Build a response object.
        /// </summary>
        /// <param name="id">Response id.</param>
        /// <param name="createdAt">Creation time, Unix seconds.</param>
        /// <param name="status">completed, incomplete, in_progress, or failed.</param>
        /// <param name="request">The request whose settings are echoed; must not be null.</param>
        /// <param name="temperature">Effective temperature.</param>
        /// <param name="output">Output items; null sends an empty array.</param>
        /// <param name="usage">Usage, or null.</param>
        /// <param name="incompleteReason">Reason when incomplete (for example <c>max_output_tokens</c>), or null.</param>
        /// <param name="error">Error object when failed, or null.</param>
        /// <returns>The response object.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="request"/> is null.</exception>
        public static JsonObject Response(string id, long createdAt, string status, ResponsesRequest request, float temperature,
            JsonArray? output, JsonObject? usage, string? incompleteReason, JsonObject? error)
        {
            ArgumentNullException.ThrowIfNull(request);
            return new JsonObject
            {
                ["id"] = id,
                ["object"] = "response",
                ["created_at"] = createdAt,
                ["status"] = status,
                ["background"] = false,
                ["error"] = error,
                ["incomplete_details"] = incompleteReason == null ? null : new JsonObject { ["reason"] = incompleteReason },
                ["instructions"] = request.Instructions,
                ["max_output_tokens"] = request.MaxOutputTokens,
                ["model"] = request.Model,
                ["output"] = output ?? new JsonArray(),
                ["parallel_tool_calls"] = request.ParallelToolCalls,
                ["previous_response_id"] = request.PreviousResponseId,
                ["reasoning"] = new JsonObject { ["effort"] = request.ReasoningEffort, ["summary"] = request.ReasoningSummary },
                ["service_tier"] = "default",
                ["store"] = request.Store,
                ["temperature"] = temperature,
                ["text"] = request.Text.DeepClone(),
                ["tool_choice"] = request.ToolChoice.DeepClone(),
                ["tools"] = request.ToolsJson.DeepClone(),
                ["top_p"] = request.TopP ?? 1.0f,
                ["truncation"] = request.Truncation,
                ["usage"] = usage,
                ["user"] = request.User,
                ["metadata"] = request.Metadata.DeepClone()
            };
        }

        /// <summary>
        /// Build a usage object.
        /// </summary>
        /// <param name="inputTokens">Prompt tokens.</param>
        /// <param name="outputTokens">Generated tokens.</param>
        /// <param name="reasoningTokens">Generated tokens spent on reasoning.</param>
        /// <returns>The usage object.</returns>
        public static JsonObject Usage(int inputTokens, int outputTokens, int reasoningTokens)
        {
            return new JsonObject
            {
                ["input_tokens"] = inputTokens,
                ["input_tokens_details"] = new JsonObject { ["cached_tokens"] = 0 },
                ["output_tokens"] = outputTokens,
                ["output_tokens_details"] = new JsonObject { ["reasoning_tokens"] = Math.Min(reasoningTokens, outputTokens) },
                ["total_tokens"] = inputTokens + outputTokens
            };
        }

        /// <summary>
        /// Build the deletion confirmation <c>{id, object:"response", deleted:true}</c>, as OpenAI documents it.
        /// </summary>
        /// <param name="id">Deleted response id.</param>
        /// <returns>The confirmation.</returns>
        public static JsonObject Deleted(string id)
        {
            return new JsonObject { ["id"] = id, ["object"] = "response", ["deleted"] = true };
        }
    }
}
