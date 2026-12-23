namespace Test.Xunit
{
    using System;
    using System.Collections.Generic;
    using System.Text.Json;
    using SharpAI.Helpers;
    using SharpAI.Http;
    using SharpAI.Models.Ollama;
    using SharpAI.Models.OpenAI;
    using SharpAI.Prompts;
    using SharpAI.Serialization;
    using SharpAI.Tools;
    using Xunit;

    /// <summary>Reasoning, tool streaming, tool history, and request binding for OpenAI and Ollama clients.</summary>
    public sealed class ChatCompatibilityTests
    {
        /// <summary>Reasoning is separated from the answer even when tags are split across tokens.</summary>
        [Fact]
        public void ReasoningSplitterSeparatesThinkingAcrossTokenBoundaries()
        {
            ReasoningSplitter splitter = new ReasoningSplitter();
            string content = "";
            string reasoning = "";
            foreach (string token in new[] { "<th", "ink>\nLet me ", "think.</th", "ink>\n\nThe answer", " is 4." })
            {
                ReasoningSegment segment = splitter.Process(token);
                content += segment.Content;
                reasoning += segment.Reasoning;
            }
            ReasoningSegment rest = splitter.Flush();
            content += rest.Content;
            reasoning += rest.Reasoning;
            Assert.Equal("The answer is 4.", content);
            Assert.Equal("Let me think.", reasoning.Trim());
        }

        /// <summary>A prompt that opened a think block makes the output reasoning until the close tag.</summary>
        [Fact]
        public void ReasoningSplitterStartsInsideWhenPromptOpensThinking()
        {
            Assert.True(ReasoningSplitter.PromptOpensReasoning("<|im_start|>assistant\n<think>\n"));
            Assert.False(ReasoningSplitter.PromptOpensReasoning("<|im_start|>assistant\n"));
            ReasoningSegment split = ReasoningSplitter.Split("weighing options</think>Done.", true);
            Assert.Equal("Done.", split.Content);
            Assert.Equal("weighing options", split.Reasoning);
        }

        /// <summary>Templates whose generation prompt opens a think block (Qwen4, DeepSeek-R1) are detected; Qwen3's
        /// disabled-thinking prefill and templates without think tags are not.</summary>
        [Fact]
        public void TemplateGenerationOpensReasoningDetectsOpeningThinkTag()
        {
            const string qwen4 = "{%- if add_generation_prompt -%}\n    {{- '<|im_start|>assistant\\n' -}}\n    {{- '<think>' -}}\n"
                + "    {%- if effort == 'off' -%}\n        {{- '</think>' -}}\n    {%- endif -%}\n{%- endif -%}";
            const string qwen3 = "{%- if add_generation_prompt %}\n    {{- '<|im_start|>assistant\\n' }}\n"
                + "    {%- if enable_thinking is defined and enable_thinking is false %}\n        {{- '<think>\\n\\n</think>\\n\\n' }}\n    {%- endif %}\n{%- endif %}";
            const string deepSeek = "{% for message in messages %}{{ message['content'] }}{% endfor %}"
                + "{% if add_generation_prompt %}{{\"<\uFF5CAssistant\uFF5C><think>\\n\"}}{% endif %}";
            const string historyOnly = "{%- for m in messages %}{{- '<think>' + m.reasoning }}{%- endfor %}"
                + "{%- if add_generation_prompt %}{{- '<|im_start|>assistant\\n' }}{%- endif %}";

            Assert.True(ReasoningSplitter.TemplateGenerationOpensReasoning(qwen4));
            Assert.True(ReasoningSplitter.TemplateGenerationOpensReasoning(deepSeek));
            Assert.False(ReasoningSplitter.TemplateGenerationOpensReasoning(qwen3));
            Assert.False(ReasoningSplitter.TemplateGenerationOpensReasoning(historyOnly));
            Assert.False(ReasoningSplitter.TemplateGenerationOpensReasoning("{{ messages }}"));
            Assert.False(ReasoningSplitter.TemplateGenerationOpensReasoning(null));
        }

        /// <summary>Suppressing reasoning closes an opened block, or pre-fills an empty one for templates that use think tags.</summary>
        [Fact]
        public void SuppressReasoningPrefillsAnEmptyBlock()
        {
            Assert.Equal("<|im_start|>assistant\n<think>\n\n\n</think>\n\n", ReasoningSplitter.SuppressReasoning("<|im_start|>assistant\n<think>\n", false));
            Assert.Equal("<|im_start|>assistant\n<think>\n\n</think>\n\n", ReasoningSplitter.SuppressReasoning("<|im_start|>assistant\n", true));
            Assert.Equal("<|im_start|>assistant\n", ReasoningSplitter.SuppressReasoning("<|im_start|>assistant\n", false));
            Assert.Equal(String.Empty, ReasoningSplitter.SuppressReasoning(null, true));
            Assert.False(ReasoningSplitter.PromptOpensReasoning(ReasoningSplitter.SuppressReasoning("<|im_start|>assistant\n", true)));
        }

        /// <summary>Unclosed reasoning (output budget ran out) is returned as reasoning, not as the answer.</summary>
        [Fact]
        public void ReasoningSplitterKeepsUnclosedReasoningOutOfContent()
        {
            ReasoningSegment split = ReasoningSplitter.Split("<think>still going");
            Assert.Equal("", split.Content);
            Assert.Equal("still going", split.Reasoning);
            Assert.Equal("a < b and <thin client>", ReasoningSplitter.Split("a < b and <thin client>").Content);
        }

        /// <summary>Content before a tool call streams; the call itself is captured and parsed.</summary>
        [Fact]
        public void ToolCallStreamFilterReleasesTextAndCapturesTheCall()
        {
            ToolCallStreamFilter filter = new ToolCallStreamFilter();
            string released = "";
            foreach (string token in new[] { "Let me check", " the weather.", " <tool", "_call>{\"name\": \"get_weather\", ", "\"arguments\": {\"city\": \"Paris\"}}</tool_call>" })
                released += filter.Process(token);
            released += filter.Flush();
            Assert.Equal("Let me check the weather. ", released);
            Assert.True(filter.Capturing);
            List<ParsedToolCall> calls = ToolCallParser.Parse(filter.Captured);
            ParsedToolCall call = Assert.Single(calls);
            Assert.Equal("get_weather", call.Name);
            Assert.Contains("Paris", call.ArgumentsJson);
        }

        /// <summary>Qwen3-Coder/Qwen4 XML tool-call bodies parse into a name and typed JSON arguments, including
        /// several calls and a call whose closing tags are missing.</summary>
        [Fact]
        public void ToolCallParserReadsXmlFunctionBodies()
        {
            string output = "<tool_call>\n<function=get_weather>\n<parameter=city>\nParis, France\n</parameter>\n"
                + "<parameter=days>\n3\n</parameter>\n<parameter=units>\n{\"temp\": \"c\"}\n</parameter>\n</function>\n</tool_call>\n"
                + "<tool_call>\n<function=get_time>\n<parameter=zone>\nCET\n";
            List<ParsedToolCall> calls = ToolCallParser.Parse(output);
            Assert.Equal(2, calls.Count);
            Assert.Equal("get_weather", calls[0].Name);
            using (JsonDocument arguments = JsonDocument.Parse(calls[0].ArgumentsJson))
            {
                Assert.Equal("Paris, France", arguments.RootElement.GetProperty("city").GetString());
                Assert.Equal(3, arguments.RootElement.GetProperty("days").GetInt32());
                Assert.Equal("c", arguments.RootElement.GetProperty("units").GetProperty("temp").GetString());
            }
            Assert.Equal("get_time", calls[1].Name);
            Assert.Equal("{\"zone\":\"CET\"}", calls[1].ArgumentsJson);
            Assert.Equal("{}", Assert.Single(ToolCallParser.Parse("<tool_call>\n<function=ping>\n</function>\n</tool_call>")).ArgumentsJson);
            Assert.Equal("get_weather", Assert.Single(ToolCallParser.Parse("<tool_call>{\"name\": \"get_weather\", \"arguments\": {}}</tool_call>")).Name);
        }

        /// <summary>Ordinary text streams token by token, and a lone '&lt;' is not held forever.</summary>
        [Fact]
        public void ToolCallStreamFilterStreamsOrdinaryText()
        {
            ToolCallStreamFilter filter = new ToolCallStreamFilter();
            Assert.Equal("Hello", filter.Process("Hello"));
            Assert.Equal(" world", filter.Process(" world"));
            Assert.Equal(" ", filter.Process(" <"));
            Assert.Equal("<b>", filter.Process("b>"));
            Assert.False(filter.Capturing);
        }

        /// <summary>Output that starts with bare JSON is captured; when it is not a tool call it becomes content.</summary>
        [Fact]
        public void ChatStreamProcessorFallsBackWhenCapturedJsonIsNotACall()
        {
            ChatStreamProcessor bare = new ChatStreamProcessor(ReasoningModeEnum.Split, false, true);
            Assert.True(bare.Process("{\"name\": \"lookup\", \"arguments\": {\"q\": 1}}").IsEmpty);
            bare.Finish();
            Assert.Equal("lookup", Assert.Single(bare.ToolCalls).Name);
            Assert.Equal("", bare.Content);

            ChatStreamProcessor plain = new ChatStreamProcessor(ReasoningModeEnum.Split, false, true);
            plain.Process("{\"answer\": 42}");
            ChatDelta last = plain.Finish();
            Assert.Empty(plain.ToolCalls);
            Assert.Equal("{\"answer\": 42}", last.Content);
            Assert.Equal("{\"answer\": 42}", plain.Content);
        }

        /// <summary>Reasoning modes: split returns it, suppress drops it, raw leaves it inline.</summary>
        [Fact]
        public void ChatStreamProcessorAppliesReasoningModes()
        {
            string output = "<think>plan</think>Answer";
            ChatStreamProcessor split = Run(ReasoningModeEnum.Split, output);
            Assert.Equal("Answer", split.Content);
            Assert.Equal("plan", split.Reasoning);
            ChatStreamProcessor suppress = Run(ReasoningModeEnum.Suppress, output);
            Assert.Equal("Answer", suppress.Content);
            Assert.Equal("", suppress.Reasoning);
            ChatStreamProcessor raw = Run(ReasoningModeEnum.Raw, output);
            Assert.Equal(output, raw.Content);
        }

        /// <summary>With parallel tool calls off, only the first call is kept.</summary>
        [Fact]
        public void ChatStreamProcessorKeepsOneCallWhenAsked()
        {
            ChatStreamProcessor processor = new ChatStreamProcessor(ReasoningModeEnum.Split, false, true, true);
            processor.Process("<tool_call>{\"name\": \"a\", \"arguments\": {}}</tool_call><tool_call>{\"name\": \"b\", \"arguments\": {}}</tool_call>");
            processor.Finish();
            Assert.Equal("a", Assert.Single(processor.ToolCalls).Name);
        }

        /// <summary>Tool history replays calls in the instructed format and merges consecutive results into one user turn.</summary>
        [Fact]
        public void ToolHistoryRendererReplaysCallsAndMergesResults()
        {
            string assistant = ToolHistoryRenderer.RenderAssistant("Checking.", new List<ParsedToolCall>
            {
                new ParsedToolCall { Name = "get_weather", ArgumentsJson = "{\"city\":\"Paris\"}" }
            });
            Assert.Equal("Checking.\n<tool_call>{\"name\": \"get_weather\", \"arguments\": {\"city\":\"Paris\"}}</tool_call>", assistant);

            List<ChatMessage> messages = new List<ChatMessage>();
            ToolHistoryRenderer.AddResult(messages, "get_weather", "18C");
            ToolHistoryRenderer.AddResult(messages, "get_time", "noon");
            ChatMessage merged = Assert.Single(messages);
            Assert.Equal("user", merged.Role);
            Assert.Contains("{\"name\": \"get_weather\", \"content\": \"18C\"}", merged.Content);
            Assert.Contains("{\"name\": \"get_time\", \"content\": \"noon\"}", merged.Content);
        }

        /// <summary>Ollama tool-call arguments bind from a JSON object and are written back as an object.</summary>
        [Fact]
        public void OllamaToolCallArgumentsBindAsObject()
        {
            Serializer serializer = new Serializer();
            OllamaGenerateChatCompletionRequest request = serializer.DeserializeJson<OllamaGenerateChatCompletionRequest>(
                "{\"model\":\"m\",\"think\":true,\"format\":{\"type\":\"object\"},\"messages\":[" +
                "{\"role\":\"assistant\",\"content\":\"\",\"thinking\":\"plan\",\"tool_calls\":[{\"function\":{\"name\":\"get_weather\",\"arguments\":{\"city\":\"Paris\"}}}]}," +
                "{\"role\":\"tool\",\"content\":\"18C\",\"tool_name\":\"get_weather\"}]}");
            Assert.Equal("true", request.Think);
            Assert.Equal("{\"type\":\"object\"}", request.Format);
            Assert.Equal("plan", request.Messages[0].Thinking);
            Assert.Equal("{\"city\":\"Paris\"}", request.Messages[0].ToolCalls[0].Function.Arguments);
            Assert.Equal("get_weather", request.Messages[1].ToolName);

            string written = serializer.SerializeJson(request.Messages[0].ToolCalls[0], false);
            Assert.Contains("\"arguments\":{\"city\":\"Paris\"}", written);
        }

        /// <summary>think accepts booleans and levels and rejects anything else.</summary>
        [Fact]
        public void OllamaThinkAcceptsBooleansAndLevels()
        {
            Serializer serializer = new Serializer();
            Assert.Equal("false", serializer.DeserializeJson<OllamaGenerateCompletionRequest>("{\"model\":\"m\",\"think\":false}").Think);
            Assert.Equal("high", serializer.DeserializeJson<OllamaGenerateCompletionRequest>("{\"model\":\"m\",\"think\":\"High\"}").Think);
            Assert.Null(serializer.DeserializeJson<OllamaGenerateCompletionRequest>("{\"model\":\"m\"}").Think);
            Assert.ThrowsAny<JsonException>(() => serializer.DeserializeJson<OllamaGenerateCompletionRequest>("{\"model\":\"m\",\"think\":\"max\"}"));
            Assert.ThrowsAny<JsonException>(() => serializer.DeserializeJson<OllamaGenerateCompletionRequest>("{\"model\":\"m\",\"think\":1}"));
        }

        /// <summary>OpenAI reasoning_effort and max_completion_tokens bind and validate.</summary>
        [Fact]
        public void OpenAIReasoningFieldsBind()
        {
            Serializer serializer = new Serializer();
            OpenAIGenerateChatCompletionRequest request = serializer.DeserializeJson<OpenAIGenerateChatCompletionRequest>(
                "{\"model\":\"m\",\"reasoning_effort\":\"none\",\"max_completion_tokens\":64,\"messages\":[{\"role\":\"user\",\"content\":\"hi\"}]}");
            Assert.Equal("none", request.ReasoningEffort);
            Assert.Equal(64, request.MaxCompletionTokens);
            Assert.ThrowsAny<Exception>(() => serializer.DeserializeJson<OpenAIGenerateChatCompletionRequest>("{\"model\":\"m\",\"reasoning_effort\":\"extreme\"}"));
            string written = serializer.SerializeJson(new OpenAIChatMessage { Role = "assistant", Content = "4", ReasoningContent = "two plus two" }, false);
            Assert.Contains("\"reasoning_content\":\"two plus two\"", written);
        }

        /// <summary>OpenAI content arrays are parsed into text and media instead of being flattened to JSON.</summary>
        [Fact]
        public void OpenAIContentPartsAreParsed()
        {
            using JsonDocument document = JsonDocument.Parse(
                "[{\"type\":\"text\",\"text\":\"Describe\"},{\"type\":\"image_url\",\"image_url\":{\"url\":\"data:image/png;base64,iVBORw0KGgo=\"}}," +
                "{\"type\":\"input_audio\",\"input_audio\":{\"data\":\"UklGRg==\",\"format\":\"wav\"}},{\"type\":\"text\",\"text\":\"both\"}]");
            OpenAIMessageContent content = OpenAIContentParser.Parse(document.RootElement.Clone());
            Assert.Equal("Describe\nboth", content.Text);
            Assert.Equal(2, content.Media.Count);
            Assert.Equal("image", content.Media[0].Kind);
            Assert.StartsWith("data:image/png", content.Media[0].Url);
            Assert.Equal("audio", content.Media[1].Kind);
            Assert.Equal("wav", content.Media[1].Format);
            Assert.Equal("plain", OpenAIContentParser.Parse("plain").Text);
            Assert.Equal("", OpenAIContentParser.Parse(null).Text);

            using JsonDocument video = JsonDocument.Parse("[{\"type\":\"video_url\",\"video_url\":{\"url\":\"x\"}}]");
            Assert.Throws<ArgumentException>(() => OpenAIContentParser.Parse(video.RootElement.Clone()));
        }

        /// <summary>Shortened embeddings are unit length; base64 is little-endian float32.</summary>
        [Fact]
        public void EmbeddingFormatterTruncatesAndEncodes()
        {
            float[] shortened = EmbeddingFormatter.Truncate(new float[] { 3f, 4f, 12f }, 2);
            Assert.Equal(2, shortened.Length);
            Assert.Equal(0.6f, shortened[0], 5);
            Assert.Equal(0.8f, shortened[1], 5);
            Assert.Throws<ArgumentOutOfRangeException>(() => EmbeddingFormatter.Truncate(new float[] { 1f }, 2));
            Assert.Equal("AACAPwAAAEAAAEBA", EmbeddingFormatter.ToBase64(new float[] { 1f, 2f, 3f }));
        }

        /// <summary>Tool instructions describe result tags and required calls.</summary>
        [Fact]
        public void ToolInstructionDescribesResultsAndRequiredCalls()
        {
            List<ToolDefinition> tools = new List<ToolDefinition> { new ToolDefinition { Name = "get_weather", Description = "Weather" } };
            string required = ToolPromptBuilder.BuildSystemInstruction(tools, false, "get_weather");
            Assert.Contains("<tool_response>", required);
            Assert.Contains("must respond with a call to the get_weather tool", required);
            Assert.Contains("at least one tool call", ToolPromptBuilder.BuildSystemInstruction(tools, true, null));
            Assert.Equal(String.Empty, ToolPromptBuilder.BuildSystemInstruction(new List<ToolDefinition>(), true, null));
        }

        private static ChatStreamProcessor Run(ReasoningModeEnum mode, string output)
        {
            ChatStreamProcessor processor = new ChatStreamProcessor(mode, false, false);
            foreach (char c in output) processor.Process(c.ToString());
            processor.Finish();
            return processor;
        }
    }
}
