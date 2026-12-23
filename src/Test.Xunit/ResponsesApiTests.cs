namespace Test.Xunit
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Text;
    using System.Text.Json.Nodes;
    using System.Threading;
    using System.Threading.Tasks;
    using SharpAI.Http;
    using SharpAI.Http.Responses;
    using SharpAI.Prompts;
    using SharpAI.Tools;
    using Xunit;

    /// <summary>Responses API request parsing, conversation building, output assembly, streaming events, storage, and paging.</summary>
    public sealed class ResponsesApiTests
    {

        /// <summary>A string input becomes one user message with an input_text part; OpenAI defaults apply.</summary>
        [Fact]
        public void StringInputBecomesOneUserMessage()
        {
            ResponsesRequest request = ResponsesRequest.Parse("{\"model\":\"m\",\"input\":\"Hello\",\"some_future_field\":{\"x\":1}}");
            Assert.Equal("m", request.Model);
            JsonObject item = Assert.IsType<JsonObject>(Assert.Single(request.Input));
            Assert.Equal("message", item["type"]!.GetValue<string>());
            Assert.Equal("user", item["role"]!.GetValue<string>());
            Assert.StartsWith("msg_", item["id"]!.GetValue<string>());
            Assert.Equal("input_text", item["content"]![0]!["type"]!.GetValue<string>());
            Assert.Equal("Hello", item["content"]![0]!["text"]!.GetValue<string>());
            Assert.True(request.Store);
            Assert.True(request.ParallelToolCalls);
            Assert.Equal("auto", request.ToolChoice.GetValue<string>());
            Assert.False(request.Stream);
            Assert.Null(request.Grammar);
        }

        /// <summary>Item arrays accept role-only messages, object arguments, and function outputs.</summary>
        [Fact]
        public void ItemArraysAreNormalized()
        {
            string body = "{\"model\":\"m\",\"input\":["
                + "{\"role\":\"developer\",\"content\":\"Be brief.\"},"
                + "{\"type\":\"message\",\"role\":\"assistant\",\"content\":\"Checking.\"},"
                + "{\"type\":\"function_call\",\"call_id\":\"call_1\",\"name\":\"get_weather\",\"arguments\":{\"city\":\"Paris\"}},"
                + "{\"type\":\"function_call_output\",\"call_id\":\"call_1\",\"output\":\"22C\"},"
                + "{\"type\":\"reasoning\",\"summary\":[],\"encrypted_content\":\"opaque\"}]}";
            ResponsesRequest request = ResponsesRequest.Parse(body);
            Assert.Equal(5, request.Input.Count);
            Assert.Equal("message", request.Input[0]!["type"]!.GetValue<string>());
            Assert.Equal("output_text", request.Input[1]!["content"]![0]!["type"]!.GetValue<string>());
            Assert.Equal("{\"city\":\"Paris\"}", request.Input[2]!["arguments"]!.GetValue<string>());
            Assert.StartsWith("fc_", request.Input[2]!["id"]!.GetValue<string>());
            Assert.All(request.Input, item => Assert.False(String.IsNullOrEmpty(item!["id"]!.GetValue<string>())));
        }

        /// <summary>Unsupported features fail with clear errors.</summary>
        [Fact]
        public void UnsupportedFeaturesAreRejected()
        {
            Assert.Throws<NotSupportedException>(() => ResponsesRequest.Parse("{\"model\":\"m\",\"input\":\"x\",\"background\":true}"));
            NotSupportedException hosted = Assert.Throws<NotSupportedException>(() => ResponsesRequest.Parse("{\"model\":\"m\",\"input\":\"x\",\"tools\":[{\"type\":\"web_search\"}]}"));
            Assert.Contains("web_search", hosted.Message);
            Assert.Throws<ArgumentException>(() => ResponsesRequest.Parse("{\"model\":\"m\",\"input\":\"x\",\"reasoning\":{\"effort\":\"extreme\"}}"));
            Assert.Throws<ArgumentException>(() => ResponsesRequest.Parse("{\"input\":\"x\"}"));
            Assert.Throws<ArgumentException>(() => ResponsesRequest.Parse("{\"model\":\"m\",\"input\":[{\"type\":\"mystery\"}]}"));
            Assert.Throws<ArgumentException>(() => ResponsesRequest.Parse("not json"));
            Assert.Throws<NotSupportedException>(() => ResponsesRequest.Parse("{\"model\":\"m\",\"input\":[{\"type\":\"item_reference\",\"id\":\"x\"}]}"));
        }

        /// <summary>Flat function tools, tool_choice, and text.format map to generation settings.</summary>
        [Fact]
        public void ToolsToolChoiceAndTextFormatAreParsed()
        {
            string body = "{\"model\":\"m\",\"input\":\"x\",\"tools\":[{\"type\":\"function\",\"name\":\"get_weather\",\"description\":\"Weather\",\"parameters\":{\"type\":\"object\",\"properties\":{\"city\":{\"type\":\"string\"}}}}],"
                + "\"tool_choice\":{\"type\":\"function\",\"name\":\"get_weather\"},\"parallel_tool_calls\":false,\"text\":{\"format\":{\"type\":\"json_object\"}},\"reasoning\":{\"effort\":\"none\"},\"max_output_tokens\":64}";
            ResponsesRequest request = ResponsesRequest.Parse(body);
            ToolDefinition tool = Assert.Single(request.Tools);
            Assert.Equal("get_weather", tool.Name);
            Assert.Contains("city", tool.ParametersJson);
            Assert.True(request.ToolsRequired);
            Assert.Equal("get_weather", request.RequiredToolName);
            Assert.False(request.ParallelToolCalls);
            Assert.NotNull(request.Grammar);
            Assert.Equal("none", request.ReasoningEffort);
            Assert.Equal(64, request.MaxOutputTokens);
            Assert.True(request.ToolsJson[0]!["strict"]!.GetValue<bool>());
            Assert.False(ResponsesRequest.Parse("{\"model\":\"m\",\"input\":\"x\",\"tool_choice\":\"none\"}").ToolsAllowed);
        }

        /// <summary>json_schema formats state the schema in the instructions; text formats leave instructions alone.</summary>
        [Fact]
        public void JsonSchemaFormatAddsSchemaInstruction()
        {
            ResponsesRequest schema = ResponsesRequest.Parse("{\"model\":\"m\",\"input\":\"x\",\"instructions\":\"Be brief.\",\"text\":{\"format\":{\"type\":\"json_schema\",\"name\":\"c\",\"schema\":{\"type\":\"object\",\"properties\":{\"city\":{\"type\":\"string\"}}}}}}");
            Assert.StartsWith("Be brief.", schema.EffectiveInstructions);
            Assert.Contains("\"city\"", schema.EffectiveInstructions);
            Assert.Null(ResponsesRequest.Parse("{\"model\":\"m\",\"input\":\"x\"}").EffectiveInstructions);
            Assert.Throws<ArgumentException>(() => ResponsesRequest.Parse("{\"model\":\"m\",\"input\":\"x\",\"text\":{\"format\":{\"type\":\"json_schema\",\"name\":\"c\"}}}"));
        }

        /// <summary>Instructions, a function call, and its output round-trip into the prompt with the tool named.</summary>
        [Fact]
        public async Task FunctionCallRoundTripRendersToolHistory()
        {
            string body = "{\"model\":\"m\",\"instructions\":\"You are terse.\",\"input\":["
                + "{\"role\":\"developer\",\"content\":\"Use metric units.\"},"
                + "{\"role\":\"user\",\"content\":\"Weather in Paris?\"},"
                + "{\"type\":\"reasoning\",\"summary\":[{\"type\":\"summary_text\",\"text\":\"ignored\"}]},"
                + "{\"type\":\"function_call\",\"call_id\":\"call_1\",\"name\":\"get_weather\",\"arguments\":\"{\\\"city\\\":\\\"Paris\\\"}\"},"
                + "{\"type\":\"function_call_output\",\"call_id\":\"call_1\",\"output\":\"22C and sunny\"}]}";
            ResponsesRequest request = ResponsesRequest.Parse(body);
            List<ChatMessage> messages = await ResponsesConversation.ToMessagesAsync(request.Input, request.Instructions, null, CancellationToken.None);

            Assert.Equal(4, messages.Count);
            Assert.Equal("system", messages[0].Role);
            Assert.Contains("You are terse.", messages[0].Content);
            Assert.Contains("Use metric units.", messages[0].Content);
            Assert.Equal("user", messages[1].Role);
            Assert.Equal("assistant", messages[2].Role);
            Assert.Contains("<tool_call>", messages[2].Content);
            Assert.Contains("get_weather", messages[2].Content);
            Assert.DoesNotContain("ignored", String.Join("\n", messages.Select(m => m.Content)));
            Assert.Equal("user", messages[3].Role);
            Assert.Contains("<tool_response>", messages[3].Content);
            Assert.Contains("\"name\": \"get_weather\"", messages[3].Content);
            Assert.Contains("22C and sunny", messages[3].Content);
        }

        /// <summary>An assistant message followed by its calls stays one assistant turn.</summary>
        [Fact]
        public async Task AssistantTextAndCallsMergeIntoOneTurn()
        {
            JsonArray items = ResponsesInput.Normalize(JsonNode.Parse("[{\"role\":\"user\",\"content\":\"hi\"},{\"type\":\"message\",\"role\":\"assistant\",\"content\":[{\"type\":\"output_text\",\"text\":\"Let me check.\"}]},"
                + "{\"type\":\"function_call\",\"call_id\":\"a\",\"name\":\"one\",\"arguments\":\"{}\"},{\"type\":\"function_call\",\"call_id\":\"b\",\"name\":\"two\",\"arguments\":\"{}\"}]"));
            List<ChatMessage> messages = await ResponsesConversation.ToMessagesAsync(items, null, null, CancellationToken.None);
            Assert.Equal(2, messages.Count);
            Assert.StartsWith("Let me check.", messages[1].Content);
            Assert.Equal(2, messages[1].Content.Split("<tool_call>").Length - 1);
        }

        /// <summary>Compaction items carry a summary SharpAI can read back; foreign content is ignored.</summary>
        [Fact]
        public async Task CompactionItemsRoundTrip()
        {
            string encoded = ResponsesConversation.EncodeCompaction("The user likes tea.");
            Assert.Equal("The user likes tea.", ResponsesConversation.DecodeCompaction(encoded));
            Assert.Null(ResponsesConversation.DecodeCompaction("gAAAAABencrypted-by-someone-else"));
            JsonArray items = ResponsesInput.Normalize(JsonNode.Parse("[{\"type\":\"compaction\",\"encrypted_content\":\"" + encoded + "\"},{\"role\":\"user\",\"content\":\"What do I like?\"}]"));
            List<ChatMessage> messages = await ResponsesConversation.ToMessagesAsync(items, "Be kind.", null, CancellationToken.None);
            Assert.Equal(2, messages.Count);
            Assert.Contains("Be kind.", messages[0].Content);
            Assert.Contains("The user likes tea.", messages[0].Content);
            string transcript = ResponsesConversation.RenderTranscript(items, null);
            Assert.Contains("Earlier summary: The user likes tea.", transcript);
            Assert.Contains("User: What do I like?", transcript);
        }

        /// <summary>file_id inputs need a resolver; without one the request fails with a clear 400-class error.</summary>
        [Fact]
        public async Task FileIdInputsWithoutResolverAreRejected()
        {
            JsonArray items = ResponsesInput.Normalize(JsonNode.Parse("[{\"role\":\"user\",\"content\":[{\"type\":\"input_text\",\"text\":\"Describe\"},{\"type\":\"input_image\",\"file_id\":\"file-0123456789abcdef0123456789abcdef\"}]}]"));
            NotSupportedException error = await Assert.ThrowsAsync<NotSupportedException>(() => ResponsesConversation.ToMessagesAsync(items, null, null, CancellationToken.None));
            Assert.Contains("SharpAI server", error.Message);
        }

        /// <summary>Output assembly trims each item and separates reasoning from the message.</summary>
        [Fact]
        public async Task OutputAssemblyBuildsReasoningAndMessageItems()
        {
            ResponsesOutputBuilder builder = new ResponsesOutputBuilder(null);
            await builder.AppendAsync(new ChatDelta(null, "\nLet me "), CancellationToken.None);
            await builder.AppendAsync(new ChatDelta(null, "think. "), CancellationToken.None);
            await builder.AppendAsync(new ChatDelta("\n\n", null), CancellationToken.None);
            await builder.AppendAsync(new ChatDelta("Hello", null), CancellationToken.None);
            await builder.AppendAsync(new ChatDelta(" world.  \n", null), CancellationToken.None);
            JsonArray output = await builder.FinishAsync(null, false, CancellationToken.None);

            Assert.Equal(2, output.Count);
            Assert.Equal("reasoning", output[0]!["type"]!.GetValue<string>());
            Assert.StartsWith("rs_", output[0]!["id"]!.GetValue<string>());
            Assert.Equal("Let me think.", output[0]!["summary"]![0]!["text"]!.GetValue<string>());
            Assert.Equal("summary_text", output[0]!["summary"]![0]!["type"]!.GetValue<string>());
            Assert.Equal("message", output[1]!["type"]!.GetValue<string>());
            Assert.Equal("completed", output[1]!["status"]!.GetValue<string>());
            Assert.Equal("assistant", output[1]!["role"]!.GetValue<string>());
            Assert.Equal("Hello world.", output[1]!["content"]![0]!["text"]!.GetValue<string>());
            Assert.Empty(output[1]!["content"]![0]!["annotations"]!.AsArray());
            Assert.Equal("Hello world.", builder.OutputText);
            Assert.Equal(0, builder.NextSequenceNumber);
        }

        /// <summary>Whitespace-only content before a tool call adds no message; calls get ids and JSON arguments.</summary>
        [Fact]
        public async Task FunctionCallsBecomeOutputItems()
        {
            ResponsesOutputBuilder builder = new ResponsesOutputBuilder(null);
            await builder.AppendAsync(new ChatDelta("\n ", null), CancellationToken.None);
            List<ParsedToolCall> calls = new List<ParsedToolCall> { new ParsedToolCall { Name = "get_weather", ArgumentsJson = "{\"city\": \"Paris\"}" } };
            JsonArray output = await builder.FinishAsync(calls, false, CancellationToken.None);
            JsonObject call = Assert.IsType<JsonObject>(Assert.Single(output));
            Assert.Equal("function_call", call["type"]!.GetValue<string>());
            Assert.StartsWith("fc_", call["id"]!.GetValue<string>());
            Assert.StartsWith("call_", call["call_id"]!.GetValue<string>());
            Assert.Equal("get_weather", call["name"]!.GetValue<string>());
            Assert.Equal("completed", call["status"]!.GetValue<string>());
            Assert.Equal("Paris", JsonNode.Parse(call["arguments"]!.GetValue<string>())!["city"]!.GetValue<string>());
        }

        /// <summary>A response cut off at the token limit marks its message incomplete.</summary>
        [Fact]
        public async Task TokenLimitMarksMessageIncomplete()
        {
            ResponsesOutputBuilder builder = new ResponsesOutputBuilder(null);
            await builder.AppendAsync(new ChatDelta("Partial", null), CancellationToken.None);
            JsonArray output = await builder.FinishAsync(null, true, CancellationToken.None);
            Assert.Equal("incomplete", output[0]!["status"]!.GetValue<string>());
        }

        /// <summary>Streaming emits OpenAI's event sequence with increasing sequence numbers and consistent item ids.</summary>
        [Fact]
        public async Task StreamingEmitsTheDocumentedEventSequence()
        {
            List<RecordedEvent> events = new List<RecordedEvent>();
            ResponsesOutputBuilder builder = new ResponsesOutputBuilder((type, data, token) =>
            {
                events.Add(new RecordedEvent { Type = type, Data = data });
                return Task.CompletedTask;
            });
            await builder.EmitAsync("response.created", new JsonObject { ["response"] = new JsonObject { ["id"] = "resp_1", ["status"] = "in_progress" } }, CancellationToken.None);
            await builder.EmitAsync("response.in_progress", new JsonObject { ["response"] = new JsonObject { ["id"] = "resp_1" } }, CancellationToken.None);
            await builder.AppendAsync(new ChatDelta(null, "Thinking"), CancellationToken.None);
            await builder.AppendAsync(new ChatDelta(null, " hard."), CancellationToken.None);
            await builder.AppendAsync(new ChatDelta("\n\nThe answer", null), CancellationToken.None);
            await builder.AppendAsync(new ChatDelta(" is 4.\n", null), CancellationToken.None);
            List<ParsedToolCall> calls = new List<ParsedToolCall> { new ParsedToolCall { Name = "add", ArgumentsJson = "{\"a\":2,\"b\":2}" } };
            JsonArray output = await builder.FinishAsync(calls, false, CancellationToken.None);
            await builder.EmitAsync("response.completed", new JsonObject { ["response"] = new JsonObject { ["output"] = output.DeepClone() } }, CancellationToken.None);

            string[] expected = new string[]
            {
                "response.created", "response.in_progress",
                "response.output_item.added", "response.reasoning_summary_part.added",
                "response.reasoning_summary_text.delta", "response.reasoning_summary_text.delta",
                "response.reasoning_summary_text.done", "response.reasoning_summary_part.done", "response.output_item.done",
                "response.output_item.added", "response.content_part.added",
                "response.output_text.delta", "response.output_text.delta",
                "response.output_text.done", "response.content_part.done", "response.output_item.done",
                "response.output_item.added", "response.function_call_arguments.delta", "response.function_call_arguments.done", "response.output_item.done",
                "response.completed"
            };
            Assert.Equal(expected, events.Select(e => e.Type).ToArray());
            for (int i = 0; i < events.Count; i++)
            {
                Assert.Equal(events[i].Type, events[i].Data["type"]!.GetValue<string>());
                Assert.Equal(i, events[i].Data["sequence_number"]!.GetValue<int>());
            }

            string messageId = output[1]!["id"]!.GetValue<string>();
            List<RecordedEvent> textDeltas = events.Where(e => e.Type == "response.output_text.delta").ToList();
            Assert.All(textDeltas, e => Assert.Equal(messageId, e.Data["item_id"]!.GetValue<string>()));
            Assert.All(textDeltas, e => Assert.Equal(1, e.Data["output_index"]!.GetValue<int>()));
            Assert.All(textDeltas, e => Assert.Equal(0, e.Data["content_index"]!.GetValue<int>()));
            Assert.Equal("The answer is 4.", String.Concat(textDeltas.Select(e => e.Data["delta"]!.GetValue<string>())));
            Assert.Equal("The answer is 4.", events.Single(e => e.Type == "response.output_text.done").Data["text"]!.GetValue<string>());
            Assert.Equal("Thinking hard.", String.Concat(events.Where(e => e.Type == "response.reasoning_summary_text.delta").Select(e => e.Data["delta"]!.GetValue<string>())));

            JsonObject added = (JsonObject)events.First(e => e.Type == "response.output_item.added" && e.Data["item"]!["type"]!.GetValue<string>() == "function_call").Data["item"]!;
            Assert.Equal(String.Empty, added["arguments"]!.GetValue<string>());
            Assert.Equal("in_progress", added["status"]!.GetValue<string>());
            RecordedEvent argumentsDone = events.Single(e => e.Type == "response.function_call_arguments.done");
            Assert.Equal("{\"a\":2,\"b\":2}", argumentsDone.Data["arguments"]!.GetValue<string>());
            Assert.Equal(output[2]!["id"]!.GetValue<string>(), argumentsDone.Data["item_id"]!.GetValue<string>());
        }

        /// <summary>The response object keeps OpenAI's explicit nulls and echoes request settings.</summary>
        [Fact]
        public void ResponseObjectKeepsExplicitNulls()
        {
            ResponsesRequest request = ResponsesRequest.Parse("{\"model\":\"m\",\"input\":\"x\",\"metadata\":{\"k\":\"v\"}}");
            JsonObject response = ResponsesObjects.Response("resp_1", 1700000000, "completed", request, 0.6f, new JsonArray(), ResponsesObjects.Usage(10, 5, 2), null, null);
            string json = ResponsesJson.Serialize(response);
            Assert.Contains("\"error\":null", json);
            Assert.Contains("\"incomplete_details\":null", json);
            Assert.Contains("\"previous_response_id\":null", json);
            Assert.Contains("\"object\":\"response\"", json);
            Assert.Equal(15, response["usage"]!["total_tokens"]!.GetValue<int>());
            Assert.Equal(2, response["usage"]!["output_tokens_details"]!["reasoning_tokens"]!.GetValue<int>());
            Assert.Equal(0, response["usage"]!["input_tokens_details"]!["cached_tokens"]!.GetValue<int>());
            Assert.Equal("v", response["metadata"]!["k"]!.GetValue<string>());
            Assert.Equal("text", response["text"]!["format"]!["type"]!.GetValue<string>());
            JsonObject incomplete = ResponsesObjects.Response("resp_2", 1, "incomplete", request, 0.6f, null, null, "max_output_tokens", null);
            Assert.Equal("max_output_tokens", incomplete["incomplete_details"]!["reason"]!.GetValue<string>());
        }

        /// <summary>The store evicts least-recently-used entries and returns independent copies.</summary>
        [Fact]
        public void StoreEvictsLeastRecentlyUsed()
        {
            ResponseStore store = new ResponseStore { MaxEntries = 2 };
            store.Put(Entry("resp_a", "t1"));
            store.Put(Entry("resp_b", "t1"));
            Assert.NotNull(store.Get("t1", "resp_a"));
            store.Put(Entry("resp_c", "t1"));
            Assert.NotNull(store.Get("t1", "resp_a"));
            Assert.Null(store.Get("t1", "resp_b"));
            Assert.NotNull(store.Get("t1", "resp_c"));
            Assert.Equal(2, store.Count);

            StoredResponse copy = store.Get("t1", "resp_a")!;
            copy.Response["status"] = "tampered";
            Assert.Equal("completed", store.Get("t1", "resp_a")!.Response["status"]!.GetValue<string>());
        }

        /// <summary>Entries expire after the time to live.</summary>
        [Fact]
        public void StoreExpiresEntries()
        {
            DateTime now = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            ResponseStore store = new ResponseStore { TimeToLive = TimeSpan.FromHours(1), Clock = () => now };
            store.Put(Entry("resp_a", "t1"));
            now = now.AddMinutes(59);
            Assert.NotNull(store.Get("t1", "resp_a"));
            now = now.AddMinutes(2);
            Assert.Null(store.Get("t1", "resp_a"));
            Assert.Equal(0, store.Count);
        }

        /// <summary>A scope cannot read or delete another scope's responses.</summary>
        [Fact]
        public void StoreIsolatesScopes()
        {
            ResponseStore store = new ResponseStore();
            store.Put(Entry("resp_a", "tenant-1"));
            Assert.Null(store.Get("tenant-2", "resp_a"));
            Assert.False(store.Delete("tenant-2", "resp_a"));
            Assert.NotNull(store.Get("tenant-1", "resp_a"));
            Assert.True(store.Delete("tenant-1", "resp_a"));
            Assert.Null(store.Get("tenant-1", "resp_a"));
            Assert.False(store.Delete("tenant-1", "resp_a"));
        }

        /// <summary>The byte budget evicts old entries holding large payloads.</summary>
        [Fact]
        public void StoreHonorsByteBudget()
        {
            ResponseStore store = new ResponseStore { MaxTotalBytes = 1048576 };
            string large = new string('x', 300000);
            for (int i = 0; i < 4; i++)
            {
                StoredResponse entry = Entry("resp_" + i, "t");
                entry.InputItems.Add(new JsonObject { ["type"] = "message", ["text"] = large });
                store.Put(entry);
            }
            Assert.Null(store.Get("t", "resp_0"));
            Assert.NotNull(store.Get("t", "resp_3"));
        }

        /// <summary>Continuation items are context, then input, then output.</summary>
        [Fact]
        public void ConversationItemsChainContextInputAndOutput()
        {
            StoredResponse entry = Entry("resp_a", "t");
            entry.ContextItems.Add(new JsonObject { ["id"] = "c1" });
            entry.InputItems.Add(new JsonObject { ["id"] = "i1" });
            entry.Response["output"] = new JsonArray { new JsonObject { ["id"] = "o1" } };
            JsonArray items = entry.ConversationItems();
            Assert.Equal(new[] { "c1", "i1", "o1" }, items.Select(i => i!["id"]!.GetValue<string>()).ToArray());
        }

        /// <summary>Input items page newest-first by default, with cursors and has_more.</summary>
        [Fact]
        public void InputItemsPaginate()
        {
            JsonArray items = new JsonArray();
            for (int i = 1; i <= 5; i++) items.Add(new JsonObject { ["id"] = "msg_" + i });

            ResponsesItemPage first = ResponsesPagination.Page(items, 2, null, null, null);
            Assert.Equal(new[] { "msg_5", "msg_4" }, Ids(first));
            Assert.True(first.HasMore);
            JsonObject list = first.ToListObject();
            Assert.Equal("list", list["object"]!.GetValue<string>());
            Assert.Equal("msg_5", list["first_id"]!.GetValue<string>());
            Assert.Equal("msg_4", list["last_id"]!.GetValue<string>());

            ResponsesItemPage next = ResponsesPagination.Page(items, 2, "desc", "msg_4", null);
            Assert.Equal(new[] { "msg_3", "msg_2" }, Ids(next));
            ResponsesItemPage last = ResponsesPagination.Page(items, 20, "desc", "msg_2", null);
            Assert.Equal(new[] { "msg_1" }, Ids(last));
            Assert.False(last.HasMore);

            ResponsesItemPage ascending = ResponsesPagination.Page(items, 20, "asc", "msg_1", "msg_4");
            Assert.Equal(new[] { "msg_2", "msg_3" }, Ids(ascending));
            Assert.False(ascending.HasMore);

            Assert.Throws<ArgumentException>(() => ResponsesPagination.Page(items, 0, null, null, null));
            Assert.Throws<ArgumentException>(() => ResponsesPagination.Page(items, 101, null, null, null));
            Assert.Throws<ArgumentException>(() => ResponsesPagination.Page(items, 5, "sideways", null, null));
            Assert.Throws<ArgumentException>(() => ResponsesPagination.Page(items, 5, null, "msg_missing", null));
            Assert.Null(ResponsesPagination.Page(new JsonArray(), 5, null, null, null).ToListObject()["first_id"]);
        }

        private static string[] Ids(ResponsesItemPage page)
        {
            return page.Data.Select(i => i!["id"]!.GetValue<string>()).ToArray();
        }

        private static StoredResponse Entry(string id, string scope)
        {
            return new StoredResponse
            {
                Id = id,
                Scope = scope,
                Response = new JsonObject { ["id"] = id, ["status"] = "completed", ["output"] = new JsonArray() }
            };
        }
    }
}
