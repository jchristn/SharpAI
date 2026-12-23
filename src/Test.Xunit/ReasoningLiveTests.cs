namespace Test.Xunit
{
    using System;
    using System.Collections.Generic;
    using System.Threading.Tasks;
    using SharpAI.Engines;
    using SharpAI.Helpers;
    using SharpAI.Prompts;
    using Test.Shared;
    using Xunit;

    /// <summary>Reasoning separation and suppression against a real model (SHARPAI_TEST_MODEL_GGUF).</summary>
    public sealed class ReasoningLiveTests
    {
        /// <summary>
        /// With reasoning suppressed the model answers directly; otherwise any think block is split away from the answer.
        /// Assertions about think tags apply only to models whose template uses them (for example Qwen3).
        /// </summary>
        [ModelTheory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task ReasoningIsSeparatedOrSuppressed(bool suppress)
        {
            using LlamaSharpEngine engine = new LlamaSharpEngine();
            await engine.InitializeAsync(ModelFixture.Path!);
            List<ChatMessage> messages = new List<ChatMessage> { new ChatMessage { Role = "user", Content = "What is 2+3? Reply with just the number." } };
            string prompt = engine.RenderEmbeddedChatPrompt(messages, true);
            if (suppress) prompt = ReasoningSplitter.SuppressReasoning(prompt, engine.UsesThinkingTags);

            string output = await engine.GenerateChatCompletionAsync(prompt, suppress ? 24 : 400, 0f, null!, null!, default);
            ReasoningSegment split = ReasoningSplitter.Split(output, ReasoningSplitter.PromptOpensReasoning(prompt));

            Assert.DoesNotContain("<think>", split.Content, StringComparison.Ordinal);
            Assert.DoesNotContain("</think>", split.Content, StringComparison.Ordinal);
            if (!engine.UsesThinkingTags) return;
            if (suppress)
            {
                Assert.Equal(String.Empty, split.Reasoning);
                Assert.Contains("5", split.Content, StringComparison.Ordinal);
            }
            else
            {
                Assert.NotEqual(String.Empty, split.Reasoning);
            }
        }
    }
}
