namespace Test.Xunit
{
    using System.Text.Json;
    using SharpAI.Hosting;
    using Xunit;

    /// <summary>Model card fields that Hugging Face allows as either a string or a list must both parse.</summary>
    public sealed class HuggingFaceCardDataTests
    {
        private static readonly JsonSerializerOptions _Options = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase
        };

        /// <summary>A list-valued base_model, as unsloth GGUF repositories publish it, keeps its first entry.</summary>
        [Fact]
        public void BaseModelListYieldsFirstEntry()
        {
            string json = "{\"id\":\"unsloth/Qwen3.8-27B-GGUF\",\"cardData\":{\"base_model\":[\"Qwen/Qwen3.8-27B\",\"Other/Model\"],\"license\":\"apache-2.0\",\"tags\":[\"unsloth\",\"qwen\"]}}";
            HuggingFaceModelMetadata metadata = JsonSerializer.Deserialize<HuggingFaceModelMetadata>(json, _Options)!;
            Assert.Equal("Qwen/Qwen3.8-27B", metadata.CardData.BaseModel);
            Assert.Equal("apache-2.0", metadata.CardData.License);
            Assert.Equal(new[] { "unsloth", "qwen" }, metadata.CardData.Tags);
        }

        /// <summary>String-valued fields still parse, and single strings become one-item lists.</summary>
        [Fact]
        public void StringFormsParse()
        {
            string json = "{\"cardData\":{\"base_model\":\"Qwen/Qwen4-35B-A3B\",\"license\":[\"mit\"],\"datasets\":\"wikitext\",\"tags\":null,\"model_name\":42}}";
            HuggingFaceModelMetadata metadata = JsonSerializer.Deserialize<HuggingFaceModelMetadata>(json, _Options)!;
            Assert.Equal("Qwen/Qwen4-35B-A3B", metadata.CardData.BaseModel);
            Assert.Equal("mit", metadata.CardData.License);
            Assert.Equal(new[] { "wikitext" }, metadata.CardData.Datasets);
            Assert.Null(metadata.CardData.Tags);
            Assert.Equal("42", metadata.CardData.ModelName);
        }

        /// <summary>The live card for each repository the user tried to pull parses.</summary>
        [Theory]
        [InlineData("{\"cardData\":{\"license\":\"apache-2.0\",\"pipeline_tag\":\"image-text-to-text\",\"base_model\":[\"Qwen/Qwen4-35B-A3B\"],\"tags\":[\"unsloth\",\"qwen\",\"qwen4_moe\"]}}", "Qwen/Qwen4-35B-A3B")]
        [InlineData("{\"cardData\":{\"base_model\":[\"Qwen/Qwen3.8-27B\"],\"license\":\"apache-2.0\",\"tags\":[\"unsloth\",\"qwen\"]}}", "Qwen/Qwen3.8-27B")]
        public void UnslothCardsParse(string json, string expectedBaseModel)
        {
            HuggingFaceModelMetadata metadata = JsonSerializer.Deserialize<HuggingFaceModelMetadata>(json, _Options)!;
            Assert.Equal(expectedBaseModel, metadata.CardData.BaseModel);
        }
    }
}
