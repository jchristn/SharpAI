namespace Test.Xunit
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text;

    using SharpAI.Classes.Runtime;
    using SharpAI.Exceptions;

    using Xunit;

    /// <summary>Architecture support is read from the native library's string table and from recorded load failures.</summary>
    [Collection("ModelArchitectureSupport")]
    public sealed class ModelArchitectureSupportTests
    {
        /// <summary>Native load errors name the rejected architecture.</summary>
        [Fact]
        public void FindsUnknownArchitectureInNativeErrors()
        {
            List<string> errors = new List<string>
            {
                "llama_model_load: error loading model: unknown model architecture: 'qwen4exp'",
                "llama_model_load_from_file_impl: failed to load model"
            };
            Assert.Equal("qwen4exp", ModelArchitectureSupport.FindUnknownArchitecture(errors));
            Assert.Null(ModelArchitectureSupport.FindUnknownArchitecture(new List<string> { "failed to load model" }));
            Assert.Null(ModelArchitectureSupport.FindUnknownArchitecture(null!));
        }

        /// <summary>Only exact NUL-delimited names in the library count, and recorded failures override the scan.</summary>
        [Fact]
        public void ScansLibraryForExactArchitectureNames()
        {
            string path = Path.Combine(Path.GetTempPath(), "sharpai-libllama-" + Guid.NewGuid().ToString("N") + ".bin");
            string previous = ModelArchitectureSupport.LibraryPath;
            try
            {
                File.WriteAllBytes(path, Encoding.ASCII.GetBytes("\u007fELF\0llama\0qwen3\0qwen3moe\0gemma3\0"));
                ModelArchitectureSupport.LibraryPath = path;
                Assert.True(ModelArchitectureSupport.IsSupported("qwen3"));
                Assert.True(ModelArchitectureSupport.IsSupported("qwen3moe"));
                Assert.False(ModelArchitectureSupport.IsSupported("qwen4exp"));
                Assert.False(ModelArchitectureSupport.IsSupported("qwen"));
                Assert.Null(ModelArchitectureSupport.IsSupported(""));
                ModelArchitectureSupport.RecordUnsupported("gemma3");
                Assert.False(ModelArchitectureSupport.IsSupported("gemma3"));

                ModelArchitectureSupport.LibraryPath = path + ".missing";
                Assert.Null(ModelArchitectureSupport.IsSupported("qwen3"));
            }
            finally
            {
                ModelArchitectureSupport.LibraryPath = previous;
                if (File.Exists(path)) File.Delete(path);
            }
        }

        /// <summary>The message names the model, the architecture, and what to do.</summary>
        [Fact]
        public void MessageExplainsWhatToDo()
        {
            string message = ModelArchitectureSupport.UnsupportedMessage("qwen4exp", "unsloth/Qwen4-35B-A3B-GGUF");
            Assert.Contains("'unsloth/Qwen4-35B-A3B-GGUF'", message, StringComparison.Ordinal);
            Assert.Contains("'qwen4exp'", message, StringComparison.Ordinal);
            Assert.Contains("LLamaSharp", message, StringComparison.Ordinal);
            Assert.Contains("upgrade SharpAI", message, StringComparison.Ordinal);
            UnsupportedModelArchitectureException error = new UnsupportedModelArchitectureException("qwen4exp", message, null!);
            Assert.Equal("qwen4exp", error.Architecture);
        }
    }
}
