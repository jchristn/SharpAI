namespace Test.Xunit
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Text;
    using SharpAI.Engines;
    using SharpAI.Prompts;
    using Xunit;

    /// <summary>Media parsing, marker rendering, and media/marker validation for multimodal chat.</summary>
    public sealed class MultimodalInputTests
    {
        private static readonly byte[] _Png = TestMedia.SolidPng(4, 4, 255, 0, 0);
        private static readonly byte[] _Jpeg = { 0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46, 0x00 };
        private static readonly byte[] _Wav = TestMedia.SilentWav(160);
        private static readonly byte[] _Id3 = Encoding.ASCII.GetBytes("ID3\u0004\u0000\u0000\u0000\u0000\u0000\u0000");
        private static readonly byte[] _Mp3Frame = { 0xFF, 0xFB, 0x90, 0x64, 0x00, 0x00 };

        private static int Count(string text, string marker)
        {
            return LlamaSharpEngine.CountMarkers(text, marker);
        }

        /// <summary>Raw base64 and data URLs decode and are sniffed by magic bytes.</summary>
        [Fact]
        public void Base64AndDataUrlsAreSniffed()
        {
            MediaInput png = MediaInput.FromBase64(Convert.ToBase64String(_Png));
            Assert.Equal(MediaKindEnum.Image, png.Kind);
            Assert.Equal("image/png", png.MediaType);
            Assert.Equal(_Png, png.Data);

            MediaInput jpeg = MediaInput.FromBase64("data:image/jpeg;base64," + Convert.ToBase64String(_Jpeg));
            Assert.Equal(MediaKindEnum.Image, jpeg.Kind);
            Assert.Equal("image/jpeg", jpeg.MediaType);

            MediaInput wav = MediaInput.FromBase64("data:audio/x-wav;base64," + Convert.ToBase64String(_Wav));
            Assert.Equal(MediaKindEnum.Audio, wav.Kind);
            Assert.Equal("audio/x-wav", wav.MediaType);

            MediaInput id3 = MediaInput.FromBase64(Convert.ToBase64String(_Id3));
            Assert.Equal(MediaKindEnum.Audio, id3.Kind);
            Assert.Equal("audio/mpeg", id3.MediaType);

            MediaInput frame = MediaInput.FromBase64(Convert.ToBase64String(_Mp3Frame), "audio/mpeg");
            Assert.Equal(MediaKindEnum.Audio, frame.Kind);
            Assert.Equal("audio/mpeg", frame.MediaType);

            // A declared type that disagrees with the bytes is replaced by the sniffed type.
            MediaInput mislabeled = MediaInput.FromBase64("data:audio/wav;base64," + Convert.ToBase64String(_Png));
            Assert.Equal(MediaKindEnum.Image, mislabeled.Kind);
            Assert.Equal("image/png", mislabeled.MediaType);

            // Whitespace inside the payload (wrapped base64) is tolerated.
            string wrapped = String.Join("\n", Chunk(Convert.ToBase64String(_Png), 16));
            Assert.Equal(_Png, MediaInput.FromBase64(wrapped).Data);
        }

        /// <summary>Other recognized formats map to the expected kinds.</summary>
        [Theory]
        [InlineData("GIF89a....", "image/gif")]
        [InlineData("RIFF....WEBPVP8 ", "image/webp")]
        [InlineData("BM............", "image/bmp")]
        [InlineData("fLaC....", "audio/flac")]
        [InlineData("OggS....", "audio/ogg")]
        public void AdditionalSignatures(string header, string expected)
        {
            Assert.Equal(expected, MediaInput.SniffMediaType(Encoding.ASCII.GetBytes(header)));
        }

        /// <summary>Invalid base64, empty payloads, non-base64 data URLs, and unknown bytes fail with FormatException.</summary>
        [Theory]
        [InlineData("not base64!!")]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("data:image/png,rawtext")]
        [InlineData("data:image/png;base64")]
        [InlineData("SGVsbG8gd29ybGQ=")]
        public void InvalidPayloadsThrowFormatException(string payload)
        {
            Assert.Throws<FormatException>(() => MediaInput.FromBase64(payload));
        }

        /// <summary>Data may not be null or empty.</summary>
        [Fact]
        public void DataRejectsNullAndEmpty()
        {
            MediaInput media = new MediaInput();
            Assert.Throws<ArgumentNullException>(() => media.Data = null!);
            Assert.Throws<ArgumentException>(() => media.Data = Array.Empty<byte>());
        }

        /// <summary>Family templates place one marker per item before the text, then a newline.</summary>
        [Fact]
        public void FamilyTemplateInsertsOneMarkerPerMediaItem()
        {
            List<ChatMessage> messages = new List<ChatMessage>
            {
                new ChatMessage { Role = "system", Content = "You describe images." },
                new ChatMessage
                {
                    Role = "user", Content = "Compare these.",
                    Media = new List<MediaInput> { MediaInput.FromBytes(_Png), MediaInput.FromBytes(_Jpeg) }
                },
                new ChatMessage { Role = "assistant", Content = "Both are images." },
                new ChatMessage { Role = "user", Content = "And this?", Media = new List<MediaInput> { MediaInput.FromBytes(_Wav) } }
            };

            string chatMl = ChatPromptBuilder.Build(ChatFormatEnum.ChatML, messages);
            Assert.Equal(3, Count(chatMl, MediaInput.DefaultMarker));
            Assert.Contains("<|im_start|>user\n<__media__><__media__>\nCompare these.", chatMl);
            Assert.Contains("<__media__>\nAnd this?", chatMl);
            Assert.True(chatMl.IndexOf("<__media__><__media__>", StringComparison.Ordinal) < chatMl.IndexOf("<__media__>\nAnd this?", StringComparison.Ordinal));

            foreach (ChatFormatEnum format in Enum.GetValues<ChatFormatEnum>())
            {
                string rendered = ChatPromptBuilder.Build(format, messages);
                Assert.True(Count(rendered, MediaInput.DefaultMarker) == 3, format + " rendered " + Count(rendered, MediaInput.DefaultMarker) + " markers");
            }

            ChatTemplateResult resolved = ChatTemplateResolver.Resolve(null, "qwen2", messages);
            Assert.False(resolved.UsedEmbeddedTemplate);
            Assert.Equal(3, Count(resolved.Prompt, MediaInput.DefaultMarker));

            List<MediaInput> collected = ChatMessage.CollectMedia(messages);
            Assert.Equal(new[] { "image/png", "image/jpeg", "audio/wav" }, collected.Select(m => m.MediaType).ToArray());

            // The caller's messages are not mutated by rendering.
            Assert.Equal("Compare these.", messages[1].Content);
        }

        /// <summary>Messages without media render exactly as before.</summary>
        [Fact]
        public void TextOnlyRenderingIsUnchanged()
        {
            List<ChatMessage> plain = new List<ChatMessage> { new ChatMessage { Role = "user", Content = "hi" } };
            List<ChatMessage> empty = new List<ChatMessage> { new ChatMessage { Role = "user", Content = "hi", Media = new List<MediaInput>() } };
            Assert.Equal(ChatPromptBuilder.Build(ChatFormatEnum.Llama3, plain), ChatPromptBuilder.Build(ChatFormatEnum.Llama3, empty));
            Assert.Equal("hi", empty[0].GetContentWithMediaMarkers());
            Assert.Equal("<m><m>", new ChatMessage { Content = "", Media = new List<MediaInput> { MediaInput.FromBytes(_Png), MediaInput.FromBytes(_Png) } }.GetContentWithMediaMarkers("<m>"));
            Assert.Empty(ChatMessage.CollectMedia(null!));
        }

        /// <summary>Marker/media count mismatches and missing modalities are rejected before any native work.</summary>
        [Fact]
        public void MarkerMediaMismatchAndMissingModalityAreRejected()
        {
            List<MediaInput> oneImage = new List<MediaInput> { MediaInput.FromBytes(_Png) };
            List<MediaInput> oneAudio = new List<MediaInput> { MediaInput.FromBytes(_Wav) };
            string marker = MediaInput.DefaultMarker;

            LlamaSharpEngine.ValidateMediaRequest("<__media__>\ndescribe", oneImage, marker, true, false, "m.gguf");

            ArgumentException none = Assert.Throws<ArgumentException>(() => LlamaSharpEngine.ValidateMediaRequest("describe", oneImage, marker, true, false, "m.gguf"));
            Assert.Contains("0 media marker", none.Message);
            ArgumentException extra = Assert.Throws<ArgumentException>(() => LlamaSharpEngine.ValidateMediaRequest("<__media__><__media__>", oneImage, marker, true, false, "m.gguf"));
            Assert.Contains("2 media marker", extra.Message);

            NotSupportedException vision = Assert.Throws<NotSupportedException>(() => LlamaSharpEngine.ValidateMediaRequest("<__media__>", oneImage, marker, false, true, "m.gguf"));
            Assert.Contains("no vision projector", vision.Message);
            Assert.Contains("m.gguf", vision.Message);
            NotSupportedException audio = Assert.Throws<NotSupportedException>(() => LlamaSharpEngine.ValidateMediaRequest("<__media__>", oneAudio, marker, true, false, "m.gguf"));
            Assert.Contains("no audio projector", audio.Message);

            Assert.Throws<ArgumentException>(() => LlamaSharpEngine.ValidateMediaRequest("<__media__>", new List<MediaInput> { null! }, marker, true, true, "m.gguf"));
        }

        /// <summary>An engine that has not loaded rejects media generation and reports no modalities.</summary>
        [Fact]
        public void UninitializedEngineHasNoMultimodalSupport()
        {
            using LlamaSharpEngine engine = new LlamaSharpEngine();
            Assert.False(engine.SupportsVision);
            Assert.False(engine.SupportsAudio);
            Assert.Equal(MediaInput.DefaultMarker, engine.MediaMarker);
            Assert.Null(engine.ProjectorPath);
            engine.ProjectorPath = "/tmp/mmproj.gguf";
            Assert.Equal("/tmp/mmproj.gguf", engine.ProjectorPath);
            Assert.Throws<InvalidOperationException>(() => engine.ValidateContext("<__media__>", new List<MediaInput> { MediaInput.FromBytes(_Png) }, 8));
        }

        private static IEnumerable<string> Chunk(string value, int size)
        {
            for (int i = 0; i < value.Length; i += size) yield return value.Substring(i, Math.Min(size, value.Length - i));
        }
    }
}
