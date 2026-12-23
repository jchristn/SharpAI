namespace Test.Xunit
{
    using System.Collections.Generic;
    using System.Linq;
    using SharpAI.Helpers;
    using SharpAI.Hosting;
    using SharpAI.Hosting.HuggingFace;
    using SharpAI.Operations;
    using SyslogLogging;
    using Xunit;

    /// <summary>Automatic GGUF selection must pick the model itself, including split models, never a draft or projector.</summary>
    public sealed class GgufSelectionTests
    {
        // Abbreviated layout and sizes of unsloth/Qwen4-35B-A3B-GGUF: every real quant is split into a folder,
        // while the only unsplit Q4_K_M file is a 229 MB speculative-decoding draft.
        private static readonly string[] _SplitRepository =
        {
            "BF16/Qwen4-35B-A3B-BF16-00001-of-00003.gguf", "BF16/Qwen4-35B-A3B-BF16-00002-of-00003.gguf", "BF16/Qwen4-35B-A3B-BF16-00003-of-00003.gguf",
            "MTP/dflash-Qwen4-35B-A3B-Q4_K_M.gguf", "MTP/dflash-Qwen4-35B-A3B-Q8_0.gguf", "MTP/mtp-Qwen4-35B-A3B-Q4_K.gguf",
            "Q8_0/Qwen4-35B-A3B-Q8_0-00001-of-00002.gguf", "Q8_0/Qwen4-35B-A3B-Q8_0-00002-of-00002.gguf",
            "UD-Q4_K_M/Qwen4-35B-A3B-UD-Q4_K_M-00001-of-00002.gguf", "UD-Q4_K_M/Qwen4-35B-A3B-UD-Q4_K_M-00002-of-00002.gguf",
            "UD-Q4_K_S/Qwen4-35B-A3B-UD-Q4_K_S-00001-of-00002.gguf", "UD-Q4_K_S/Qwen4-35B-A3B-UD-Q4_K_S-00002-of-00002.gguf",
            "mmproj-F16.gguf"
        };

        private static List<GgufFileInfo> Describe(IEnumerable<string> paths)
        {
            HuggingFaceClient client = new HuggingFaceClient(new LoggingModule(), null!);
            return paths.Select(path => new GgufFileInfo
            {
                Path = path,
                Size = 1,
                QuantizationType = client.ExtractQuantizationFromFilename(path),
                IsMainModel = HuggingFaceClient.IsModelEntryFile(path)
            }).ToList();
        }

        private static GgufFileInfo SelectAutomatically(List<GgufFileInfo> files)
        {
            List<GgufFileInfo> candidates = files.Where(f => !GgufSelector.IsAuxiliaryFile(f.Path)).ToList();
            return GgufSelector.SortByOllamaPreference(candidates).First();
        }

        /// <summary>The first part of a split set is the model's entry point; later parts are not.</summary>
        [Theory]
        [InlineData("UD-Q4_K_M/Qwen4-35B-A3B-UD-Q4_K_M-00001-of-00002.gguf", true)]
        [InlineData("UD-Q4_K_M/Qwen4-35B-A3B-UD-Q4_K_M-00002-of-00002.gguf", false)]
        [InlineData("Qwen3.8-27B-UD-Q4_K_M.gguf", true)]
        [InlineData("", false)]
        public void EntryFileDetection(string path, bool expected)
        {
            Assert.Equal(expected, HuggingFaceClient.IsModelEntryFile(path));
        }

        /// <summary>Projectors and speculative-decoding drafts are companions, not models.</summary>
        [Theory]
        [InlineData("mmproj-F16.gguf", true)]
        [InlineData("MTP/dflash-Qwen4-35B-A3B-Q4_K_M.gguf", true)]
        [InlineData("MTP/mtp-Qwen4-35B-A3B-Q4_K.gguf", true)]
        [InlineData("mtp-model-Q4_K_M.gguf", true)]
        [InlineData("draft/small-Q4_K_M.gguf", true)]
        [InlineData("UD-Q4_K_M/Qwen4-35B-A3B-UD-Q4_K_M-00001-of-00002.gguf", false)]
        [InlineData("Qwen3.8-27B-UD-Q4_K_M.gguf", false)]
        [InlineData("smtp-model.gguf", false)]
        public void AuxiliaryFileDetection(string path, bool expected)
        {
            Assert.Equal(expected, GgufSelector.IsAuxiliaryFile(path));
        }

        /// <summary>A repository with only split quants selects the full Q4_K_M set, not the unsplit draft.</summary>
        [Fact]
        public void SplitRepositorySelectsCompleteQ4KMSet()
        {
            List<GgufFileInfo> files = Describe(_SplitRepository);
            GgufFileInfo selected = SelectAutomatically(files);
            Assert.Equal("UD-Q4_K_M/Qwen4-35B-A3B-UD-Q4_K_M-00001-of-00002.gguf", selected.Path);
            List<GgufFileInfo> shards = GgufShards.Select(files, selected);
            Assert.Equal(new[] { "UD-Q4_K_M/Qwen4-35B-A3B-UD-Q4_K_M-00001-of-00002.gguf", "UD-Q4_K_M/Qwen4-35B-A3B-UD-Q4_K_M-00002-of-00002.gguf" }, shards.Select(f => f.Path));
        }

        /// <summary>A repository of unsplit files still picks its own Q4_K_M file.</summary>
        [Fact]
        public void UnsplitRepositoryKeepsPreviousChoice()
        {
            List<GgufFileInfo> files = Describe(new[] { "Qwen3.8-27B-UD-Q4_K_M.gguf", "Qwen3.8-27B-Q8_0.gguf", "Qwen3.8-27B-Q2_K.gguf", "mmproj-F16.gguf" });
            Assert.Equal("Qwen3.8-27B-UD-Q4_K_M.gguf", SelectAutomatically(files).Path);
        }
    }
}
