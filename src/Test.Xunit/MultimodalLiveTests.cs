namespace Test.Xunit
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using SharpAI.Engines;
    using SharpAI.Operations;
    using SharpAI.Prompts;
    using Xunit;
    using global::Xunit.Abstractions;

    /// <summary>
    /// Live image and audio input through MTMD. Opt in with SHARPAI_TEST_VISION_GGUF (a vision model with an
    /// mmproj*.gguf beside it), SHARPAI_TEST_AUDIO_GGUF (an audio model with its projector beside it), and
    /// SHARPAI_TEST_AUDIO_WAV (a short spoken 16-bit PCM WAV containing the word "hello").
    /// </summary>
    public sealed class MultimodalLiveTests
    {
        private const string VisionVariable = "SHARPAI_TEST_VISION_GGUF";
        private const string AudioVariable = "SHARPAI_TEST_AUDIO_GGUF";
        private const string WavVariable = "SHARPAI_TEST_AUDIO_WAV";
        private readonly ITestOutputHelper _Output;

        public MultimodalLiveTests(ITestOutputHelper output) { _Output = output; }

        private static async Task<LlamaSharpEngine> LoadAsync(string variable)
        {
            LlamaSharpEngine engine = new LlamaSharpEngine();
            await engine.InitializeAsync(Environment.GetEnvironmentVariable(variable)!);
            return engine;
        }

        private static ChatTemplateResult Render(LlamaSharpEngine engine, List<ChatMessage> messages)
        {
            return ChatTemplateResolver.Resolve(engine, engine.Architecture, messages);
        }

        /// <summary>A vision model names the color of a solid image, streams for two images, and validates markers.</summary>
        [MultimodalLiveFact(VisionVariable)]
        public async Task VisionModelDescribesImages()
        {
            using LlamaSharpEngine engine = await LoadAsync(VisionVariable);
            Assert.True(engine.SupportsVision);
            Assert.False(String.IsNullOrEmpty(engine.ProjectorPath));

            List<ChatMessage> messages = new List<ChatMessage>
            {
                new ChatMessage
                {
                    Role = "user", Content = "What color is this image? Answer with one word.",
                    Media = new List<MediaInput> { MediaInput.FromBytes(TestMedia.SolidPng(256, 256, 255, 0, 0)) }
                }
            };
            ChatTemplateResult rendered = Render(engine, messages);
            List<MediaInput> media = ChatMessage.CollectMedia(messages);
            InferenceStatistics statistics = new InferenceStatistics();
            string answer = await engine.GenerateChatCompletionAsync(rendered.Prompt, media, 16, 0f, null, null, CancellationToken.None, statistics);
            _Output.WriteLine("vision answer: " + answer + " (prompt tokens " + statistics.PromptTokens + ", completion " + statistics.CompletionTokens + ")");
            Assert.Contains("red", answer, StringComparison.OrdinalIgnoreCase);
            Assert.True(statistics.PromptTokens > engine.CountTokens(rendered.Prompt), "media tokens must be counted");
            Assert.True(statistics.FirstTokenDurationNanoseconds > 0);

            List<ChatMessage> two = new List<ChatMessage>
            {
                new ChatMessage
                {
                    Role = "user", Content = "Name the color of each of the two images, in order.",
                    Media = new List<MediaInput>
                    {
                        MediaInput.FromBytes(TestMedia.SolidPng(128, 128, 255, 0, 0)),
                        MediaInput.FromBytes(TestMedia.SolidPng(128, 128, 0, 0, 255))
                    }
                }
            };
            ChatTemplateResult renderedTwo = Render(engine, two);
            StringBuilder streamed = new StringBuilder();
            await foreach (string piece in engine.GenerateChatCompletionStreamAsync(renderedTwo.Prompt, ChatMessage.CollectMedia(two), 32, 0f, null, null, CancellationToken.None))
                streamed.Append(piece);
            _Output.WriteLine("two-image answer: " + streamed);
            Assert.Contains("blue", streamed.ToString(), StringComparison.OrdinalIgnoreCase);

            await Assert.ThrowsAsync<ArgumentException>(() => engine.GenerateChatCompletionAsync("no marker", media, 8, 0f, null, null, CancellationToken.None));
            await Assert.ThrowsAsync<NotSupportedException>(() => engine.GenerateChatCompletionAsync(engine.MediaMarker, new List<MediaInput> { MediaInput.FromBytes(TestMedia.SilentWav(1600)) }, 8, 0f, null, null, CancellationToken.None));

            // Null media is the text-only path.
            string text = await engine.GenerateChatCompletionAsync(Render(engine, new List<ChatMessage> { new ChatMessage { Role = "user", Content = "Say hi." } }).Prompt, null, 8, 0f, null, null, CancellationToken.None);
            _Output.WriteLine("text answer: " + text);
            Assert.False(String.IsNullOrWhiteSpace(text));
        }

        /// <summary>An audio model transcribes a short spoken clip.</summary>
        [MultimodalLiveFact(AudioVariable, WavVariable)]
        public async Task AudioModelTranscribesSpeech()
        {
            using LlamaSharpEngine engine = await LoadAsync(AudioVariable);
            Assert.True(engine.SupportsAudio);

            List<ChatMessage> messages = new List<ChatMessage>
            {
                new ChatMessage
                {
                    Role = "user", Content = "What does the speaker say?",
                    Media = new List<MediaInput> { MediaInput.FromBytes(File.ReadAllBytes(Environment.GetEnvironmentVariable(WavVariable)!)) }
                }
            };
            ChatTemplateResult rendered = Render(engine, messages);
            InferenceStatistics statistics = new InferenceStatistics();
            string answer = await engine.GenerateChatCompletionAsync(rendered.Prompt, ChatMessage.CollectMedia(messages), 48, 0f, null, null, CancellationToken.None, statistics);
            _Output.WriteLine("audio answer: " + answer + " (prompt tokens " + statistics.PromptTokens + ")");
            Assert.Contains("hello", answer, StringComparison.OrdinalIgnoreCase);

            if (!engine.SupportsVision)
                await Assert.ThrowsAsync<NotSupportedException>(() => engine.GenerateChatCompletionAsync(engine.MediaMarker, new List<MediaInput> { MediaInput.FromBytes(TestMedia.SolidPng(8, 8, 1, 2, 3)) }, 8, 0f, null, null, CancellationToken.None));
        }
    }
}
