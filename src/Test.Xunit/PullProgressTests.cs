namespace Test.Xunit
{
    using System.Text.Json;
    using SharpAI.Operations;
    using SharpAI.Serialization;
    using Xunit;

    /// <summary>Ollama-compatible /api/pull progress records.</summary>
    public sealed class PullProgressTests
    {
        private const string Digest = "sha256:6a0746a1ec1aef3e7ec53868f220ff6e389f6f8ef87a01d77c96807de94ca2aa";
        private static readonly Serializer _Serializer = new Serializer();

        [Fact]
        public void DownloadingRecordCarriesOllamaAndSharpAIFields()
        {
            ModelPullProgress report = new ModelPullProgress { Path = "/tmp/stage/model.gguf", FileName = "model.gguf", Digest = Digest, FileIndex = 1, FileCount = 2, Downloaded = 50, Total = 200, Fraction = 0.25m };
            using JsonDocument document = JsonDocument.Parse(_Serializer.SerializeJson(OllamaPullProgressFormatter.Downloading(report), false));
            JsonElement root = document.RootElement;
            Assert.Equal("pulling 6a0746a1ec1a", root.GetProperty("status").GetString());
            Assert.Equal(Digest, root.GetProperty("digest").GetString());
            Assert.Equal(50, root.GetProperty("completed").GetInt64());
            Assert.Equal(200, root.GetProperty("total").GetInt64());
            Assert.Equal(50, root.GetProperty("downloaded").GetInt64());
            Assert.Equal(0.25m, root.GetProperty("percent").GetDecimal());
            Assert.Equal("model.gguf", root.GetProperty("file").GetString());
            Assert.Equal(1, root.GetProperty("fileIndex").GetInt32());
            Assert.Equal(2, root.GetProperty("fileCount").GetInt32());
        }

        [Fact]
        public void UnknownDigestFallsBackToFileNameAndOmitsDigest()
        {
            ModelPullProgress report = new ModelPullProgress { Path = "/tmp/stage/model.gguf", FileName = "model.gguf", Downloaded = 0, Total = 10 };
            using JsonDocument document = JsonDocument.Parse(_Serializer.SerializeJson(OllamaPullProgressFormatter.Downloading(report), false));
            Assert.Equal("pulling model.gguf", document.RootElement.GetProperty("status").GetString());
            Assert.False(document.RootElement.TryGetProperty("digest", out JsonElement _));
        }

        [Fact]
        public void ClosingRecordsFollowOllamaSequence()
        {
            using JsonDocument verifying = JsonDocument.Parse(_Serializer.SerializeJson(OllamaPullProgressFormatter.Closing(OllamaPullProgressFormatter.VerifyingDigest, 300), false));
            Assert.Equal("verifying sha256 digest", verifying.RootElement.GetProperty("status").GetString());
            Assert.Equal(300, verifying.RootElement.GetProperty("completed").GetInt64());
            using JsonDocument writing = JsonDocument.Parse(_Serializer.SerializeJson(OllamaPullProgressFormatter.Closing(OllamaPullProgressFormatter.WritingManifest, 300), false));
            Assert.Equal("writing manifest", writing.RootElement.GetProperty("status").GetString());
            using JsonDocument success = JsonDocument.Parse(_Serializer.SerializeJson(OllamaPullProgressFormatter.Closing(OllamaPullProgressFormatter.Success, 300), false));
            Assert.Equal("success", success.RootElement.GetProperty("status").GetString());
            Assert.Equal(1m, success.RootElement.GetProperty("percent").GetDecimal());
            Assert.Equal(300, success.RootElement.GetProperty("total").GetInt64());
        }
    }
}
