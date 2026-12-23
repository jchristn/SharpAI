namespace Test.Xunit
{
    using System;
    using System.Text.Json;
    using System.Text.Json.Nodes;
    using System.Threading;
    using SharpAI.Helpers;
    using SharpAI.Models.Ollama;
    using SharpAI.Serialization;
    using Xunit;

    /// <summary>Ollama keep_alive parsing and request binding.</summary>
    public sealed class KeepAliveTests
    {
        private static readonly Serializer _Serializer = new Serializer();

        [Theory]
        [InlineData("0", 0)]
        [InlineData("300", 300)]
        [InlineData("1.5", 1.5)]
        [InlineData("10s", 10)]
        [InlineData("5m", 300)]
        [InlineData("1h30m", 5400)]
        [InlineData("300ms", 0.3)]
        [InlineData("1h2m3s", 3723)]
        [InlineData("1.5h", 5400)]
        [InlineData(" 2m ", 120)]
        [InlineData("1000000us", 1)]
        public void ParsesSecondsAndDurations(string value, double seconds)
        {
            TimeSpan? parsed = KeepAliveParser.Parse(value);
            Assert.NotNull(parsed);
            Assert.Equal(seconds, parsed!.Value.TotalSeconds, 6);
        }

        [Theory]
        [InlineData("-1")]
        [InlineData("-5m")]
        [InlineData("-0.5")]
        public void NegativeMeansForever(string value)
        {
            Assert.Equal(Timeout.InfiniteTimeSpan, KeepAliveParser.Parse(value));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        public void AbsentIsNull(string? value)
        {
            Assert.Null(KeepAliveParser.Parse(value!));
            Assert.True(KeepAliveParser.TryParse(value!, out TimeSpan? result));
            Assert.Null(result);
        }

        [Theory]
        [InlineData("5 minutes")]
        [InlineData("never")]
        [InlineData("5x")]
        [InlineData("m5")]
        [InlineData("1h-30m")]
        [InlineData("NaN")]
        public void RejectsMalformed(string value)
        {
            Assert.False(KeepAliveParser.TryParse(value, out TimeSpan? _));
            Assert.Throws<FormatException>(() => KeepAliveParser.Parse(value));
        }

        [Fact]
        public void FormatsSeconds()
        {
            Assert.Null(KeepAliveParser.Format(null));
            Assert.Equal("-1", KeepAliveParser.Format(Timeout.InfiniteTimeSpan));
            Assert.Equal("300", KeepAliveParser.Format(TimeSpan.FromMinutes(5)));
            Assert.Equal("0", KeepAliveParser.Format(TimeSpan.Zero));
        }

        [Theory]
        [InlineData("0", "0")]
        [InlineData("-1", "-1")]
        [InlineData("120", "120")]
        [InlineData("1.5", "1.5")]
        [InlineData("\"5m\"", "5m")]
        [InlineData("\"300\"", "300")]
        [InlineData("null", null)]
        public void RequestsBindNumbersAndStrings(string json, string? expected)
        {
            OllamaGenerateChatCompletionRequest chat = _Serializer.DeserializeJson<OllamaGenerateChatCompletionRequest>("{\"model\":\"m\",\"keep_alive\":" + json + "}");
            OllamaGenerateCompletionRequest generate = _Serializer.DeserializeJson<OllamaGenerateCompletionRequest>("{\"model\":\"m\",\"keep_alive\":" + json + "}");
            OllamaGenerateEmbeddingsRequest embed = _Serializer.DeserializeJson<OllamaGenerateEmbeddingsRequest>("{\"model\":\"m\",\"input\":\"x\",\"keep_alive\":" + json + "}");
            Assert.Equal(expected, chat.KeepAlive);
            Assert.Equal(expected, generate.KeepAlive);
            Assert.Equal(expected, embed.KeepAlive);
        }

        [Fact]
        public void NumericZeroParsesAsUnloadAndNegativeAsForever()
        {
            OllamaGenerateCompletionRequest zero = _Serializer.DeserializeJson<OllamaGenerateCompletionRequest>("{\"model\":\"m\",\"keep_alive\":0}");
            Assert.Equal(TimeSpan.Zero, KeepAliveParser.Parse(zero.KeepAlive));
            OllamaGenerateCompletionRequest forever = _Serializer.DeserializeJson<OllamaGenerateCompletionRequest>("{\"model\":\"m\",\"keep_alive\":-1}");
            Assert.Equal(Timeout.InfiniteTimeSpan, KeepAliveParser.Parse(forever.KeepAlive));
        }

        [Theory]
        [InlineData("\"soon\"")]
        [InlineData("true")]
        [InlineData("{}")]
        [InlineData("[1]")]
        public void InvalidValuesRaiseJsonException(string json)
        {
            Assert.ThrowsAny<JsonException>(() => _Serializer.DeserializeJson<OllamaGenerateCompletionRequest>("{\"model\":\"m\",\"keep_alive\":" + json + "}"));
            Assert.ThrowsAny<JsonException>(() => _Serializer.DeserializeJson<OllamaGenerateChatCompletionRequest>("{\"model\":\"m\",\"keep_alive\":" + json + "}"));
            Assert.ThrowsAny<JsonException>(() => _Serializer.DeserializeJson<OllamaGenerateEmbeddingsRequest>("{\"model\":\"m\",\"keep_alive\":" + json + "}"));
        }

        [Fact]
        public void SerializesAsString()
        {
            OllamaGenerateCompletionRequest request = new OllamaGenerateCompletionRequest { Model = "m", KeepAlive = "5m" };
            JsonNode node = JsonNode.Parse(_Serializer.SerializeJson(request, false))!;
            Assert.Equal("5m", node["keep_alive"]!.GetValue<string>());
        }
    }
}
