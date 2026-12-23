namespace Test.Xunit
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text.Json.Nodes;
    using SharpAI.Helpers;
    using SharpAI.Models;
    using SharpAI.Serialization;
    using Xunit;

    /// <summary>Ollama capability detection from synthetic GGUF metadata and projector files.</summary>
    public sealed class ModelCapabilityTests : IDisposable
    {
        private readonly string _Directory = Path.Combine(Path.GetTempPath(), "sharpai-capabilities-" + Guid.NewGuid());
        public ModelCapabilityTests() { Directory.CreateDirectory(_Directory); }
        public void Dispose() { Directory.Delete(_Directory, true); }

        private static Dictionary<string, object> Llama(string? template = null)
        {
            Dictionary<string, object> metadata = new Dictionary<string, object>
            {
                { "general.architecture", "llama" }, { "general.parameter_count", (ulong)1000 },
                { "llama.context_length", (uint)4096 }
            };
            if (template != null) metadata["tokenizer.chat_template"] = template;
            return metadata;
        }

        [Fact]
        public void PlainCompletionModel()
        {
            ModelCapabilityInfo info = ModelCapabilityDetector.FromMetadata(Llama("{{ messages }}"));
            Assert.Equal(new List<string> { "completion" }, info.Capabilities);
            Assert.Equal("llama", info.Architecture);
            Assert.Equal(4096, info.ContextLength);
            Assert.Equal(1000, info.ParameterCount);
            Assert.Equal("{{ messages }}", info.ChatTemplate);
        }

        [Fact]
        public void ToolsThinkingAndInsertFromTemplateAndVocabulary()
        {
            Dictionary<string, object> metadata = Llama("{% if tools %}<tool_call>{% endif %}{% if enable_thinking %}<think>{% endif %}");
            metadata["tokenizer.ggml.fim_pre_token_id"] = (uint)5;
            ModelCapabilityInfo info = ModelCapabilityDetector.FromMetadata(metadata);
            Assert.Equal(new List<string> { "completion", "tools", "insert", "thinking" }, info.Capabilities);
            Assert.True(info.Has("TOOLS"));
        }

        [Fact]
        public void EmbeddingOnlyArchitecture()
        {
            Dictionary<string, object> metadata = new Dictionary<string, object> { { "general.architecture", "bert" }, { "tokenizer.chat_template", "tools" } };
            ModelCapabilityInfo info = ModelCapabilityDetector.FromMetadata(metadata);
            Assert.Equal(new List<string> { "embedding" }, info.Capabilities);
        }

        [Fact]
        public void ExplicitFlagsOverrideMetadata()
        {
            ModelCapabilityInfo info = ModelCapabilityDetector.FromMetadata(Llama(), null, true, true);
            Assert.Equal(new List<string> { "completion", "embedding" }, info.Capabilities);
        }

        [Fact]
        public void ProjectorKeysSelectVisionAndAudio()
        {
            Assert.Contains("vision", ModelCapabilityDetector.FromMetadata(Llama(), new Dictionary<string, object>()).Capabilities);
            ModelCapabilityInfo audio = ModelCapabilityDetector.FromMetadata(Llama(), new Dictionary<string, object> { { "clip.has_vision_encoder", false }, { "clip.has_audio_encoder", true } });
            Assert.DoesNotContain("vision", audio.Capabilities);
            Assert.Contains("audio", audio.Capabilities);
            ModelCapabilityInfo both = ModelCapabilityDetector.FromMetadata(Llama(), new Dictionary<string, object> { { "clip.has_vision_encoder", true }, { "clip.has_audio_encoder", true } });
            Assert.Equal(new List<string> { "completion", "vision", "audio" }, both.Capabilities);
        }

        [Fact]
        public void DetectsFromFilesAndFindsProjector()
        {
            string modelDirectory = Path.Combine(_Directory, Guid.NewGuid().ToString());
            Directory.CreateDirectory(modelDirectory);
            string model = Path.Combine(modelDirectory, "model.gguf");
            File.WriteAllBytes(model, GgufFixture.Create(3, Llama("{% if tools %}x{% endif %}")));
            Assert.Null(ModelCapabilityDetector.FindProjectorPath(modelDirectory));
            Assert.Null(ModelCapabilityDetector.FindProjectorPath(null!));
            Assert.Null(ModelCapabilityDetector.FindProjectorPath(Path.Combine(_Directory, "missing")));
            Assert.Equal(new List<string> { "completion", "tools" }, ModelCapabilityDetector.Detect(model, modelDirectory).Capabilities);

            string projector = Path.Combine(modelDirectory, "MMPROJ-model-f16.gguf");
            File.WriteAllBytes(projector, GgufFixture.Create(3, new Dictionary<string, object> { { "general.architecture", "clip" }, { "clip.has_vision_encoder", true } }));
            Assert.Equal(Path.GetFullPath(projector), ModelCapabilityDetector.FindProjectorPath(modelDirectory));
            ModelCapabilityInfo info = ModelCapabilityDetector.Detect(model, modelDirectory);
            Assert.Equal(new List<string> { "completion", "tools", "vision" }, info.Capabilities);
            Assert.Equal(Path.GetFullPath(projector), info.ProjectorPath);

            info.Capabilities.Add("mutated");
            Assert.DoesNotContain("mutated", ModelCapabilityDetector.Detect(model, modelDirectory).Capabilities);
            Assert.DoesNotContain("vision", ModelCapabilityDetector.Detect(model, null).Capabilities);
        }

        [Fact]
        public void LocalModelDetailsUseCapabilityArray()
        {
            Serializer serializer = new Serializer();
            ModelFile model = new ModelFile { Name = "m", Completions = true, Embeddings = false };
            JsonNode basic = JsonNode.Parse(serializer.SerializeJson(model.ToOllamaModelDetails(), false))!;
            Assert.Equal("[\"completion\"]", basic["capabilities"]!.ToJsonString());
            JsonNode detailed = JsonNode.Parse(serializer.SerializeJson(model.ToOllamaModelDetails(new List<string> { "completion", "vision" }), false))!;
            Assert.Equal("[\"completion\",\"vision\"]", detailed["capabilities"]!.ToJsonString());
        }
    }
}
