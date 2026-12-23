namespace SharpAI.Http.Responses
{
    using System;
    using System.Collections.Generic;
    using System.Text;
    using System.Text.Json;
    using System.Text.Json.Nodes;
    using System.Threading;
    using System.Threading.Tasks;
    using SharpAI.Tools;

    /// <summary>
    /// Assembles Responses <c>output</c> items (reasoning, message, function_call) from generated deltas and, when a sink
    /// is supplied, emits the matching streaming events with increasing <c>sequence_number</c> values: item added/done,
    /// summary part and text events for reasoning, content part and <c>output_text</c> events for messages, and
    /// function-call argument events. Leading and trailing whitespace of each item is dropped, so the deltas of an item
    /// concatenate exactly to its final text. One instance per response; not thread-safe.
    /// </summary>
    public sealed class ResponsesOutputBuilder
    {
        #region Public-Members

        /// <summary>
        /// Output items assembled so far. Items still open are present in their in-progress form.
        /// </summary>
        public JsonArray Output
        {
            get { return _Output; }
        }

        /// <summary>
        /// The <c>sequence_number</c> the next event will carry. Starts at 0.
        /// </summary>
        public int NextSequenceNumber
        {
            get { return _Sequence; }
        }

        /// <summary>
        /// Final answer text across message items, in order. Never null.
        /// </summary>
        public string OutputText
        {
            get { return _AllText.ToString(); }
        }

        #endregion

        #region Private-Members

        private readonly Func<string, JsonObject, CancellationToken, Task>? _Sink;
        private readonly JsonArray _Output = new JsonArray();
        private readonly StringBuilder _Text = new StringBuilder();
        private readonly StringBuilder _AllText = new StringBuilder();
        private int _Sequence;
        private string _OpenKind = String.Empty;
        private string _OpenId = String.Empty;
        private int _OpenIndex = -1;
        private string _Pending = String.Empty;

        #endregion

        #region Constructors-and-Factories

        /// <summary>
        /// Create a builder.
        /// </summary>
        /// <param name="sink">Receives each event's type and data (which already carries <c>type</c> and
        /// <c>sequence_number</c>); null assembles output without events.</param>
        public ResponsesOutputBuilder(Func<string, JsonObject, CancellationToken, Task>? sink)
        {
            _Sink = sink;
        }

        #endregion

        #region Public-Methods

        /// <summary>
        /// Emit one event: <c>type</c> and <c>sequence_number</c> are placed first, followed by the fields of
        /// <paramref name="data"/>. Does nothing without a sink.
        /// </summary>
        /// <param name="type">Event type, for example <c>response.created</c>.</param>
        /// <param name="data">Event fields; may be null.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>Task.</returns>
        public async Task EmitAsync(string type, JsonObject? data, CancellationToken token)
        {
            if (_Sink == null) return;
            JsonObject payload = new JsonObject { ["type"] = type, ["sequence_number"] = _Sequence++ };
            if (data != null)
            {
                foreach (KeyValuePair<string, JsonNode?> entry in data) payload[entry.Key] = entry.Value?.DeepClone();
            }
            await _Sink(type, payload, token).ConfigureAwait(false);
        }

        /// <summary>
        /// Add generated reasoning and answer text.
        /// </summary>
        /// <param name="delta">Delta; must not be null.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>Task.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="delta"/> is null.</exception>
        public async Task AppendAsync(ChatDelta delta, CancellationToken token)
        {
            ArgumentNullException.ThrowIfNull(delta);
            if (delta.Reasoning.Length > 0) await AppendKindAsync("reasoning", delta.Reasoning, token).ConfigureAwait(false);
            if (delta.Content.Length > 0) await AppendKindAsync("message", delta.Content, token).ConfigureAwait(false);
        }

        /// <summary>
        /// Close the open item and add function calls.
        /// </summary>
        /// <param name="calls">Parsed tool calls; null adds none.</param>
        /// <param name="incomplete">True when generation stopped at the token limit, which marks an open message incomplete.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>The output items. Never null.</returns>
        public async Task<JsonArray> FinishAsync(IReadOnlyList<ParsedToolCall>? calls, bool incomplete, CancellationToken token)
        {
            await CloseAsync(incomplete ? "incomplete" : "completed", token).ConfigureAwait(false);
            if (calls == null) return _Output;

            foreach (ParsedToolCall call in calls)
            {
                if (call == null || String.IsNullOrEmpty(call.Name)) continue;
                string arguments = NormalizeArguments(call.ArgumentsJson);
                string id = ResponsesIds.New("fc");
                string callId = ResponsesIds.New("call", 12);
                int index = _Output.Count;
                JsonObject added = FunctionCall(id, callId, call.Name, String.Empty, "in_progress");
                _Output.Add(added);
                await EmitAsync("response.output_item.added", new JsonObject { ["output_index"] = index, ["item"] = added.DeepClone() }, token).ConfigureAwait(false);
                await EmitAsync("response.function_call_arguments.delta", new JsonObject { ["item_id"] = id, ["output_index"] = index, ["delta"] = arguments }, token).ConfigureAwait(false);
                await EmitAsync("response.function_call_arguments.done", new JsonObject { ["item_id"] = id, ["output_index"] = index, ["name"] = call.Name, ["arguments"] = arguments }, token).ConfigureAwait(false);
                JsonObject done = FunctionCall(id, callId, call.Name, arguments, "completed");
                _Output[index] = done;
                await EmitAsync("response.output_item.done", new JsonObject { ["output_index"] = index, ["item"] = done.DeepClone() }, token).ConfigureAwait(false);
            }
            return _Output;
        }

        #endregion

        #region Private-Methods

        private async Task AppendKindAsync(string kind, string text, CancellationToken token)
        {
            if (_OpenKind != kind)
            {
                if (String.IsNullOrWhiteSpace(text)) return;
                await CloseAsync("completed", token).ConfigureAwait(false);
                await OpenAsync(kind, token).ConfigureAwait(false);
                text = text.TrimStart();
            }

            string combined = _Pending + text;
            string body = combined.TrimEnd();
            _Pending = combined.Substring(body.Length);
            if (body.Length == 0) return;
            _Text.Append(body);
            if (kind == "reasoning")
                await EmitAsync("response.reasoning_summary_text.delta", new JsonObject { ["item_id"] = _OpenId, ["output_index"] = _OpenIndex, ["summary_index"] = 0, ["delta"] = body }, token).ConfigureAwait(false);
            else
                await EmitAsync("response.output_text.delta", new JsonObject { ["item_id"] = _OpenId, ["output_index"] = _OpenIndex, ["content_index"] = 0, ["delta"] = body, ["logprobs"] = new JsonArray() }, token).ConfigureAwait(false);
        }

        private async Task OpenAsync(string kind, CancellationToken token)
        {
            _OpenKind = kind;
            _OpenIndex = _Output.Count;
            _Text.Clear();
            _Pending = String.Empty;
            if (kind == "reasoning")
            {
                _OpenId = ResponsesIds.New("rs");
                JsonObject item = new JsonObject { ["id"] = _OpenId, ["type"] = "reasoning", ["summary"] = new JsonArray() };
                _Output.Add(item);
                await EmitAsync("response.output_item.added", new JsonObject { ["output_index"] = _OpenIndex, ["item"] = item.DeepClone() }, token).ConfigureAwait(false);
                await EmitAsync("response.reasoning_summary_part.added", new JsonObject
                {
                    ["item_id"] = _OpenId, ["output_index"] = _OpenIndex, ["summary_index"] = 0, ["part"] = SummaryPart(String.Empty)
                }, token).ConfigureAwait(false);
                return;
            }

            _OpenId = ResponsesIds.New("msg");
            JsonObject message = new JsonObject { ["id"] = _OpenId, ["type"] = "message", ["status"] = "in_progress", ["role"] = "assistant", ["content"] = new JsonArray() };
            _Output.Add(message);
            await EmitAsync("response.output_item.added", new JsonObject { ["output_index"] = _OpenIndex, ["item"] = message.DeepClone() }, token).ConfigureAwait(false);
            await EmitAsync("response.content_part.added", new JsonObject
            {
                ["item_id"] = _OpenId, ["output_index"] = _OpenIndex, ["content_index"] = 0, ["part"] = TextPart(String.Empty)
            }, token).ConfigureAwait(false);
        }

        private async Task CloseAsync(string status, CancellationToken token)
        {
            if (_OpenKind.Length == 0) return;
            string text = _Text.ToString();
            JsonObject item;
            if (_OpenKind == "reasoning")
            {
                await EmitAsync("response.reasoning_summary_text.done", new JsonObject { ["item_id"] = _OpenId, ["output_index"] = _OpenIndex, ["summary_index"] = 0, ["text"] = text }, token).ConfigureAwait(false);
                await EmitAsync("response.reasoning_summary_part.done", new JsonObject
                {
                    ["item_id"] = _OpenId, ["output_index"] = _OpenIndex, ["summary_index"] = 0, ["part"] = SummaryPart(text)
                }, token).ConfigureAwait(false);
                item = new JsonObject { ["id"] = _OpenId, ["type"] = "reasoning", ["summary"] = new JsonArray { SummaryPart(text) } };
            }
            else
            {
                await EmitAsync("response.output_text.done", new JsonObject { ["item_id"] = _OpenId, ["output_index"] = _OpenIndex, ["content_index"] = 0, ["text"] = text, ["logprobs"] = new JsonArray() }, token).ConfigureAwait(false);
                await EmitAsync("response.content_part.done", new JsonObject
                {
                    ["item_id"] = _OpenId, ["output_index"] = _OpenIndex, ["content_index"] = 0, ["part"] = TextPart(text)
                }, token).ConfigureAwait(false);
                item = new JsonObject { ["id"] = _OpenId, ["type"] = "message", ["status"] = status, ["role"] = "assistant", ["content"] = new JsonArray { TextPart(text) } };
                _AllText.Append(text);
            }
            _Output[_OpenIndex] = item;
            await EmitAsync("response.output_item.done", new JsonObject { ["output_index"] = _OpenIndex, ["item"] = item.DeepClone() }, token).ConfigureAwait(false);
            _OpenKind = String.Empty;
            _OpenId = String.Empty;
            _OpenIndex = -1;
            _Pending = String.Empty;
            _Text.Clear();
        }

        private static JsonObject SummaryPart(string text)
        {
            return new JsonObject { ["type"] = "summary_text", ["text"] = text };
        }

        private static JsonObject TextPart(string text)
        {
            return new JsonObject { ["type"] = "output_text", ["text"] = text, ["annotations"] = new JsonArray() };
        }

        private static JsonObject FunctionCall(string id, string callId, string name, string arguments, string status)
        {
            return new JsonObject
            {
                ["id"] = id, ["type"] = "function_call", ["status"] = status, ["arguments"] = arguments, ["call_id"] = callId, ["name"] = name
            };
        }

        // Arguments must be a JSON object string; anything unparsable is wrapped so clients can still parse it.
        private static string NormalizeArguments(string? arguments)
        {
            if (String.IsNullOrWhiteSpace(arguments)) return "{}";
            try
            {
                using JsonDocument document = JsonDocument.Parse(arguments);
                if (document.RootElement.ValueKind == JsonValueKind.Object) return document.RootElement.GetRawText();
                return JsonSerializer.Serialize(new Dictionary<string, JsonElement> { ["value"] = document.RootElement.Clone() });
            }
            catch (JsonException)
            {
                return JsonSerializer.Serialize(new Dictionary<string, string> { ["input"] = arguments });
            }
        }

        #endregion
    }
}
