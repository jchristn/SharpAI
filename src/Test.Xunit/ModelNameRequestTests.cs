namespace Test.Xunit
{
    using System.Text.Json.Nodes;
    using SharpAI.Models.Ollama;
    using SharpAI.Serialization;
    using Xunit;

    /// <summary>Ollama requests that name a model by 'model' or legacy 'name'.</summary>
    public sealed class ModelNameRequestTests
    {
        private static readonly Serializer _Serializer = new Serializer();

        [Theory]
        [InlineData("{\"model\":\"owner/repo:Q4_K_M\"}", "owner/repo:Q4_K_M")]
        [InlineData("{\"name\":\"owner/repo:Q4_K_M\"}", "owner/repo:Q4_K_M")]
        [InlineData("{\"model\":\"a\",\"name\":\"b\"}", "a")]
        [InlineData("{\"model\":\"a:b:c\"}", "a:b:c")]
        public void DeleteAcceptsModelOrName(string json, string expected)
        {
            Assert.Equal(expected, _Serializer.DeserializeJson<OllamaDeleteModelRequest>(json).Model);
            Assert.Equal(expected, _Serializer.DeserializeJson<OllamaUnloadModelRequest>(json).Model);
            Assert.Equal(expected, _Serializer.DeserializeJson<OllamaShowModelInfoRequest>(json).Model);
        }

        [Theory]
        [InlineData("{}")]
        [InlineData("{\"model\":null}")]
        [InlineData("{\"name\":\"\"}")]
        [InlineData("{\"model\":\"   \"}")]
        public void MissingNameDeserializesWithoutThrowing(string json)
        {
            // Hosts turn an empty name into HTTP 400; deserialization itself must never throw (which surfaced as 500).
            OllamaDeleteModelRequest delete = _Serializer.DeserializeJson<OllamaDeleteModelRequest>(json);
            Assert.True(string.IsNullOrWhiteSpace(delete.Model));
            Assert.True(string.IsNullOrWhiteSpace(_Serializer.DeserializeJson<OllamaUnloadModelRequest>(json).Model));
            Assert.True(string.IsNullOrWhiteSpace(_Serializer.DeserializeJson<OllamaShowModelInfoRequest>(json).Model));
        }

        [Fact]
        public void SerializationEmitsBothNamesForOlderServers()
        {
            JsonNode node = JsonNode.Parse(_Serializer.SerializeJson(new OllamaDeleteModelRequest { Model = "x" }, false))!;
            Assert.Equal("x", node["model"]!.GetValue<string>());
            Assert.Equal("x", node["name"]!.GetValue<string>());
            OllamaUnloadModelRequest unload = new OllamaUnloadModelRequest { Name = "y" };
            Assert.Equal("y", unload.Model);
        }
    }
}
