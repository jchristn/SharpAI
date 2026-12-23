namespace Test.Xunit
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Text;
    using System.Text.Json;
    using System.Text.Json.Nodes;
    using System.Threading;
    using System.Threading.Tasks;
    using SharpAI.Http;
    using SharpAI.Http.Audio;
    using SharpAI.Http.Files;
    using SharpAI.Http.Multipart;
    using SharpAI.Models.OpenAI;
    using SharpAI.Prompts;
    using Xunit;

    /// <summary>Multipart parsing, the per-tenant file store, file inputs, and transcript post-processing.</summary>
    public sealed class FilesAndAudioTests : IDisposable
    {
        private readonly string _Root = Path.Combine(Path.GetTempPath(), "sharpai-files-" + Guid.NewGuid().ToString("N"));

        /// <summary>Remove the temporary store.</summary>
        public void Dispose()
        {
            if (Directory.Exists(_Root)) Directory.Delete(_Root, true);
        }

        private static byte[] Form(string boundary, params string[] sections)
        {
            List<byte> body = new List<byte>();
            foreach (string section in sections) body.AddRange(Encoding.UTF8.GetBytes("--" + boundary + "\r\n" + section + "\r\n"));
            body.AddRange(Encoding.UTF8.GetBytes("--" + boundary + "--\r\n"));
            return body.ToArray();
        }

        /// <summary>Text fields and a binary file part parse with their names, file name, and type intact.</summary>
        [Fact]
        public void MultipartParsesFieldsAndBinaryFiles()
        {
            byte[] binary = new byte[] { 0x00, 0x0D, 0x0A, 0x2D, 0x2D, 0xFF, 0x0D, 0x0A };
            List<byte> body = new List<byte>();
            body.AddRange(Encoding.ASCII.GetBytes("--XyZ\r\nContent-Disposition: form-data; name=\"purpose\"\r\n\r\nvision\r\n"));
            body.AddRange(Encoding.ASCII.GetBytes("--XyZ\r\nContent-Disposition: form-data; name=\"file\"; filename=\"a b.bin\"\r\nContent-Type: application/octet-stream\r\n\r\n"));
            body.AddRange(binary);
            body.AddRange(Encoding.ASCII.GetBytes("\r\n--XyZ\r\nContent-Disposition: form-data; name=\"timestamp_granularities[]\"\r\n\r\nword\r\n"));
            body.AddRange(Encoding.ASCII.GetBytes("--XyZ\r\nContent-Disposition: form-data; name=\"timestamp_granularities[]\"\r\n\r\nsegment\r\n--XyZ--\r\n"));

            MultipartForm form = MultipartFormParser.Parse(body.ToArray(), "multipart/form-data; boundary=XyZ", 1 << 20);
            Assert.Equal("vision", form.GetText("purpose"));
            MultipartPart file = form.Get("file")!;
            Assert.True(file.IsFile);
            Assert.Equal("a b.bin", file.FileName);
            Assert.Equal("application/octet-stream", file.ContentType);
            Assert.Equal(binary, file.Data);
            Assert.Equal(new[] { "word", "segment" }, form.GetAllText("timestamp_granularities[]").ToArray());
            Assert.Null(form.Get("missing"));
        }

        /// <summary>Quoted boundaries, RFC 5987 file names, and an empty file part are handled.</summary>
        [Fact]
        public void MultipartHandlesQuotedBoundaryAndEncodedFilename()
        {
            byte[] body = Form("a:b c",
                "Content-Disposition: form-data; name=\"file\"; filename=\"fallback.txt\"; filename*=UTF-8''r%C3%A9sum%C3%A9.txt\r\nContent-Type: text/plain\r\n\r\nhi",
                "Content-Disposition: form-data; name=\"empty\"; filename=\"\"\r\n\r\n");
            MultipartForm form = MultipartFormParser.Parse(body, "multipart/form-data; charset=utf-8; boundary=\"a:b c\"", 1 << 20);
            Assert.Equal("r\u00E9sum\u00E9.txt", form.Get("file")!.FileName);
            Assert.Equal("hi", form.Get("file")!.GetText());
            Assert.Empty(form.Get("empty")!.Data);
            Assert.Equal("a:b c", MultipartFormParser.GetBoundary("multipart/form-data; boundary=\"a:b c\""));
            Assert.True(MultipartFormParser.IsMultipart("Multipart/Form-Data; boundary=x"));
            Assert.False(MultipartFormParser.IsMultipart("application/json"));
            Assert.False(MultipartFormParser.IsMultipart(null));
        }

        /// <summary>Missing boundaries, truncated bodies, and oversize bodies fail with specific exceptions.</summary>
        [Fact]
        public void MultipartRejectsMalformedAndOversizeBodies()
        {
            byte[] body = Form("b", "Content-Disposition: form-data; name=\"x\"\r\n\r\nvalue");
            Assert.Throws<FormatException>(() => MultipartFormParser.Parse(body, "multipart/form-data", 1 << 20));
            Assert.Throws<FormatException>(() => MultipartFormParser.Parse(body, "multipart/form-data; boundary=other", 1 << 20));
            Assert.Throws<FormatException>(() => MultipartFormParser.Parse(Encoding.ASCII.GetBytes("--b\r\nContent-Disposition: form-data; name=\"x\"\r\n\r\nno end"), "multipart/form-data; boundary=b", 1 << 20));
            Assert.Throws<FormatException>(() => MultipartFormParser.Parse(Form("b", "Content-Type: text/plain\r\n\r\nno name"), "multipart/form-data; boundary=b", 1 << 20));
            MultipartTooLargeException tooLarge = Assert.Throws<MultipartTooLargeException>(() => MultipartFormParser.Parse(body, "multipart/form-data; boundary=b", 10));
            Assert.Equal(10, tooLarge.LimitBytes);
        }

        /// <summary>Files round-trip with metadata; client names never become paths.</summary>
        [Fact]
        public async Task FileStoreSavesReadsAndKeepsNamesOutOfPaths()
        {
            FileStore store = new FileStore(_Root);
            byte[] data = Encoding.UTF8.GetBytes("hello");
            StoredFile saved = await store.SaveAsync("tenant-1", "../../etc/passwd", "user_data", "text/plain", data, CancellationToken.None);
            Assert.Matches("^file-[0-9a-f]{32}$", saved.Id);
            Assert.Equal("passwd", saved.Filename);
            Assert.Equal(5, saved.Bytes);
            Assert.Equal(data, await store.ReadAsync("tenant-1", saved.Id, CancellationToken.None));
            Assert.All(Directory.GetFiles(_Root, "*", SearchOption.AllDirectories), path => Assert.StartsWith(saved.Id, Path.GetFileName(path)));
            Assert.False(File.Exists(Path.Combine(_Root, "etc", "passwd")));

            JsonObject fileObject = saved.ToFileObject();
            Assert.Equal("file", fileObject["object"]!.GetValue<string>());
            Assert.Equal("processed", fileObject["status"]!.GetValue<string>());
            Assert.Null(store.Get("tenant-1", "../" + saved.Id));
            Assert.Null(store.Get("tenant-1", "file-../../x"));
            Assert.Equal("upload", FileStore.SanitizeFilename(".."));
            Assert.Equal("a.txt", FileStore.SanitizeFilename("C:\\dir\\a.txt"));
        }

        /// <summary>Tenants cannot see, read, list, or delete each other's files.</summary>
        [Fact]
        public async Task FileStoreIsolatesTenants()
        {
            FileStore store = new FileStore(_Root);
            StoredFile saved = await store.SaveAsync("tenant-1", "a.txt", "user_data", "text/plain", new byte[] { 1 }, CancellationToken.None);
            Assert.Null(store.Get("tenant-2", saved.Id));
            Assert.Null(await store.ReadAsync("tenant-2", saved.Id, CancellationToken.None));
            Assert.Empty(store.List("tenant-2", null, null, null, 100).Files);
            Assert.False(store.Delete("tenant-2", saved.Id));
            Assert.NotNull(store.Get("tenant-1", saved.Id));
            Assert.NotNull(await store.SaveAsync("../escape", "b.txt", "user_data", null, new byte[] { 2 }, CancellationToken.None));
            Assert.All(Directory.GetDirectories(_Root), dir => Assert.StartsWith(_Root, Path.GetFullPath(dir)));
        }

        /// <summary>Listing filters by purpose, orders by creation time, pages with after, and deletion removes both files.</summary>
        [Fact]
        public async Task FileStoreListsAndDeletes()
        {
            FileStore store = new FileStore(_Root);
            StoredFile first = await store.SaveAsync("t", "1.txt", "user_data", null, new byte[] { 1 }, CancellationToken.None);
            await Task.Delay(1100);
            StoredFile second = await store.SaveAsync("t", "2.png", "vision", null, new byte[] { 2 }, CancellationToken.None);
            await Task.Delay(1100);
            StoredFile third = await store.SaveAsync("t", "3.txt", "user_data", null, new byte[] { 3 }, CancellationToken.None);

            Assert.Equal(new[] { third.Id, second.Id, first.Id }, store.List("t", null, null, null, 100).Files.Select(f => f.Id).ToArray());
            Assert.Equal(new[] { first.Id, third.Id }, store.List("t", "user_data", "asc", null, 100).Files.Select(f => f.Id).ToArray());
            StoredFilePage page = store.List("t", null, "desc", null, 1);
            Assert.True(page.HasMore);
            Assert.Equal(new[] { second.Id }, store.List("t", null, "desc", third.Id, 1).Files.Select(f => f.Id).ToArray());
            Assert.Throws<ArgumentException>(() => store.List("t", null, "up", null, 10));

            Assert.True(store.Delete("t", second.Id));
            Assert.False(store.Delete("t", second.Id));
            Assert.Null(store.Get("t", second.Id));
            Assert.Equal(4, Directory.GetFiles(_Root, "*", SearchOption.AllDirectories).Length);
        }

        /// <summary>Images and audio are sniffed; UTF-8 text is inlined; binary data is unsupported.</summary>
        [Fact]
        public void InputFilesAreClassified()
        {
            Assert.Equal(InputFileKindEnum.Image, InputFileClassifier.Classify(new InputFileContent { Data = TestMedia.SolidPng(2, 2, 0, 0, 0), MediaType = "application/octet-stream", Filename = "x" }));
            Assert.Equal(InputFileKindEnum.Audio, InputFileClassifier.Classify(new InputFileContent { Data = TestMedia.SilentWav(16), Filename = "x.wav" }));
            InputFileContent text = new InputFileContent { Data = Encoding.UTF8.GetBytes("caf\u00E9 notes"), MediaType = "application/octet-stream", Filename = "notes.md" };
            Assert.Equal(InputFileKindEnum.Text, InputFileClassifier.Classify(text));
            Assert.Contains("notes.md", InputFileClassifier.ToPromptText(text));
            Assert.Contains("caf\u00E9 notes", InputFileClassifier.ToPromptText(text));
            Assert.Equal(InputFileKindEnum.Text, InputFileClassifier.Classify(new InputFileContent { Data = Encoding.UTF8.GetBytes("{}"), MediaType = "application/json", Filename = "x" }));
            Assert.Equal(InputFileKindEnum.Unsupported, InputFileClassifier.Classify(new InputFileContent { Data = new byte[] { 0x25, 0x50, 0x44, 0x46, 0x00, 0xC3 }, MediaType = "application/pdf", Filename = "x.pdf" }));
            Assert.Equal(InputFileKindEnum.Unsupported, InputFileClassifier.Classify(new InputFileContent { Data = new byte[] { 0xC3, 0x28 }, MediaType = "text/plain", Filename = "bad.txt" }));
        }

        /// <summary>Chat file parts resolve through the resolver: text is inlined, images become media, unknown ids are 404s.</summary>
        [Fact]
        public async Task ChatFilePartsResolveThroughTheResolver()
        {
            StubFileResolver resolver = new StubFileResolver();
            resolver.Files["file-a"] = new InputFileContent { Data = Encoding.UTF8.GetBytes("Line one"), MediaType = "text/plain", Filename = "a.txt" };
            resolver.Files["file-b"] = new InputFileContent { Data = TestMedia.SolidPng(2, 2, 0, 0, 255), MediaType = "image/png", Filename = "b.png" };
            List<OpenAIChatMessage> source = new List<OpenAIChatMessage>
            {
                new OpenAIChatMessage { Role = "user", Content = JsonSerializer.Deserialize<JsonElement>("[{\"type\":\"text\",\"text\":\"Summarize\"},{\"type\":\"file\",\"file\":{\"file_id\":\"file-a\"}},{\"type\":\"file\",\"file\":{\"file_id\":\"file-b\"}}]") }
            };
            List<ChatMessage> messages = await ChatMessageBuilder.FromOpenAIAsync(source, resolver, CancellationToken.None);
            ChatMessage message = Assert.Single(messages);
            Assert.Contains("Summarize", message.Content);
            Assert.Contains("Line one", message.Content);
            MediaInput media = Assert.Single(message.Media);
            Assert.Equal(MediaKindEnum.Image, media.Kind);

            List<OpenAIChatMessage> missing = new List<OpenAIChatMessage>
            {
                new OpenAIChatMessage { Role = "user", Content = JsonSerializer.Deserialize<JsonElement>("[{\"type\":\"file\",\"file\":{\"file_id\":\"file-zzz\"}}]") }
            };
            WatsonWebserver.Core.WebserverException notFound = await Assert.ThrowsAsync<WatsonWebserver.Core.WebserverException>(() => ChatMessageBuilder.FromOpenAIAsync(missing, resolver, CancellationToken.None));
            Assert.Contains("file-zzz", notFound.Message);
            NotSupportedException noResolver = await Assert.ThrowsAsync<NotSupportedException>(() => ChatMessageBuilder.FromOpenAIAsync(missing, null, CancellationToken.None));
            Assert.Contains("file_id", noResolver.Message);
        }

        /// <summary>Inline file_data in a chat file part decodes without a store.</summary>
        [Fact]
        public async Task ChatInlineFileDataIsDecoded()
        {
            string data = "data:text/plain;base64," + Convert.ToBase64String(Encoding.UTF8.GetBytes("inline text"));
            List<OpenAIChatMessage> source = new List<OpenAIChatMessage>
            {
                new OpenAIChatMessage { Role = "user", Content = JsonSerializer.Deserialize<JsonElement>("[{\"type\":\"file\",\"file\":{\"file_data\":\"" + data + "\",\"filename\":\"n.txt\"}}]") }
            };
            List<ChatMessage> messages = await ChatMessageBuilder.FromOpenAIAsync(source, null, CancellationToken.None);
            Assert.Contains("inline text", Assert.Single(messages).Content);
        }

        /// <summary>Preambles and wrapping quotes are removed; ordinary text is untouched.</summary>
        [Theory]
        [InlineData("The speaker says: \"Hello there.\"", "Hello there.")]
        [InlineData("The speaker says, \"Hello there\".", "Hello there.")]
        [InlineData("Here is the transcription: Good morning everyone.", "Good morning everyone.")]
        [InlineData("Sure! Here's the transcript of the audio:\n\nGood morning.", "Good morning.")]
        [InlineData("Translation: Where is the station?", "Where is the station?")]
        [InlineData("\u201CThis is a test.\u201D", "This is a test.")]
        [InlineData("  Plain words with no framing.  ", "Plain words with no framing.")]
        [InlineData("He said \"stop\" and left.", "He said \"stop\" and left.")]
        [InlineData("Speaker 1: We should begin.", "We should begin.")]
        [InlineData("", "")]
        [InlineData("I'm \u0000a\u0000 test", "I'm a test")]
        [InlineData("The speaker says: \"Hello world, this is a test. Hello world, this is a test.\"", "Hello world, this is a test.")]
        [InlineData("no no no", "no no no")]
        public void TranscriptsAreCleaned(string raw, string expected)
        {
            Assert.Equal(expected, TranscriptCleaner.Clean(raw));
        }

        /// <summary>SRT and VTT render one cue spanning the audio.</summary>
        [Fact]
        public void SubtitlesRenderOneCue()
        {
            Assert.Equal("1\n00:00:00,000 --> 00:01:02,500\nHello.\n\n", TranscriptFormatter.Srt(" Hello. ", 62.5));
            Assert.Equal("WEBVTT\n\n00:00:00.000 --> 01:00:00.001\nHello.\n\n", TranscriptFormatter.Vtt("Hello.", 3600.001));
            JsonObject verbose = TranscriptFormatter.VerboseJson("transcribe", "english", 2.0, "Hi", 0f, null);
            Assert.Equal(2.0, verbose["segments"]![0]!["end"]!.GetValue<double>());
            Assert.Equal(" Hi", verbose["segments"]![0]!["text"]!.GetValue<string>());
            Assert.Equal("english", TranscriptFormatter.LanguageName("en"));
            Assert.Equal("french", TranscriptFormatter.LanguageName("FR"));
            Assert.Equal("klingon", TranscriptFormatter.LanguageName("Klingon"));
            Assert.Null(TranscriptFormatter.LanguageName(" "));
        }

        /// <summary>WAV duration comes from the data chunk and byte rate; unknown data has no duration.</summary>
        [Fact]
        public void AudioDurationIsReadFromHeaders()
        {
            Assert.Equal(1.0, AudioDuration.TryGetSeconds(TestMedia.SilentWav(16000))!.Value, 3);
            Assert.Equal(0.5, AudioDuration.TryGetSeconds(TestMedia.SilentWav(8000))!.Value, 3);
            Assert.Null(AudioDuration.TryGetSeconds(Encoding.ASCII.GetBytes("not audio at all")));
            Assert.Null(AudioDuration.TryGetSeconds(null));

            byte[] flac = new byte[42];
            Encoding.ASCII.GetBytes("fLaC").CopyTo(flac, 0);
            flac[4] = 0x80; flac[7] = 34;
            // 16000 Hz (0x03E80) in 20 bits at STREAMINFO offset 10; 48000 total samples in the 36-bit field.
            flac[8 + 10] = 0x03; flac[8 + 11] = 0xE8; flac[8 + 12] = 0x00;
            flac[8 + 15] = 0x00; flac[8 + 16] = 0xBB; flac[8 + 17] = 0x80;
            Assert.Equal(3.0, AudioDuration.TryGetSeconds(flac)!.Value, 3);

            // 128 kbps MPEG-1 layer III frames, constant bitrate: 16000 bytes is one second.
            byte[] mp3 = new byte[16000];
            mp3[0] = 0xFF; mp3[1] = 0xFB; mp3[2] = 0x90; mp3[3] = 0x64;
            Assert.Equal(1.0, AudioDuration.TryGetSeconds(mp3)!.Value, 2);
        }

        /// <summary>The transcription prompt carries the audio and asks for only the spoken words.</summary>
        [Fact]
        public void TranscriptionPromptCarriesAudio()
        {
            MediaInput audio = MediaInput.FromBytes(TestMedia.SilentWav(160), "audio/wav");
            List<ChatMessage> messages = AudioTranscriptionHandler.BuildMessages(audio, false, "german", "Names: Jürgen");
            Assert.Equal("system", messages[0].Role);
            Assert.Contains("german", messages[0].Content);
            Assert.Contains("J\u00FCrgen", messages[0].Content);
            Assert.Single(messages[1].Media);
            Assert.Equal("What does the speaker say?", messages[1].Content);
            List<ChatMessage> translation = AudioTranscriptionHandler.BuildMessages(audio, true, null, null);
            Assert.Contains("English", translation[0].Content);
        }
    }
}
