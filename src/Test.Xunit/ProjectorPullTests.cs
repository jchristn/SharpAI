namespace Test.Xunit
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Threading.Tasks;
    using SharpAI.Database;
    using SharpAI.Helpers;
    using SharpAI.Hosting;
    using SharpAI.Hosting.HuggingFace;
    using SharpAI.Models;
    using SharpAI.Operations;
    using SharpAI.Services;
    using SyslogLogging;
    using Xunit;

    /// <summary>Multimodal projectors are chosen, downloaded next to the model, counted, and ignored as model entries.</summary>
    public sealed class ProjectorPullTests : IDisposable
    {
        private readonly string _Directory = Path.Combine(Path.GetTempPath(), "sharpai-projector-" + Guid.NewGuid());

        public ProjectorPullTests() { Directory.CreateDirectory(_Directory); }

        public void Dispose() { if (Directory.Exists(_Directory)) Directory.Delete(_Directory, true); }

        private static GgufFileInfo File(string path, long size) { return new GgufFileInfo { Path = path, Size = size }; }

        /// <summary>F16 wins over BF16, F32, and Q8_0 regardless of size; then the order falls back to size.</summary>
        [Fact]
        public void ProjectorPreferenceOrder()
        {
            List<GgufFileInfo> listing = new List<GgufFileInfo>
            {
                File("model-Q4_K_M.gguf", 4000), File("mmproj-model-Q8_0.gguf", 100), File("mmproj-model-BF16.gguf", 200),
                File("mmproj-model-f32.gguf", 400), File("mmproj-model-f16.gguf", 250), File("mmproj-model-Q4_K.gguf", 50)
            };
            Assert.Equal("mmproj-model-f16.gguf", GgufSelector.SelectProjector(listing, "model-Q4_K_M.gguf")!.Path);
            listing.RemoveAll(f => f.Path.EndsWith("f16.gguf", StringComparison.Ordinal));
            Assert.Equal("mmproj-model-BF16.gguf", GgufSelector.SelectProjector(listing, "model-Q4_K_M.gguf")!.Path);
            listing.RemoveAll(f => f.Path.Contains("BF16"));
            Assert.Equal("mmproj-model-f32.gguf", GgufSelector.SelectProjector(listing, "model-Q4_K_M.gguf")!.Path);
            listing.RemoveAll(f => f.Path.Contains("f32"));
            Assert.Equal("mmproj-model-Q8_0.gguf", GgufSelector.SelectProjector(listing, "model-Q4_K_M.gguf")!.Path);
            listing.RemoveAll(f => f.Path.Contains("Q8_0"));
            Assert.Equal("mmproj-model-Q4_K.gguf", GgufSelector.SelectProjector(listing, "model-Q4_K_M.gguf")!.Path);
            listing.RemoveAll(f => f.Path.Contains("mmproj"));
            Assert.Null(GgufSelector.SelectProjector(listing, "model-Q4_K_M.gguf"));
            Assert.Null(GgufSelector.SelectProjector(null!, null!));
        }

        /// <summary>A projector beside the selected model is preferred; otherwise any folder in the repository is used.</summary>
        [Fact]
        public void ProjectorFolderPreference()
        {
            List<GgufFileInfo> listing = new List<GgufFileInfo>
            {
                File("Q4_K_M/model-Q4_K_M.gguf", 4000), File("Q4_K_M/mmproj-Q8_0.gguf", 100), File("mmproj-F16.gguf", 250)
            };
            Assert.Equal("Q4_K_M/mmproj-Q8_0.gguf", GgufSelector.SelectProjector(listing, "Q4_K_M/model-Q4_K_M.gguf")!.Path);
            Assert.Equal("mmproj-F16.gguf", GgufSelector.SelectProjector(listing, "model-Q8_0.gguf")!.Path);
            Assert.Equal("Q4_K_M/mmproj-Q8_0.gguf", GgufSelector.SelectProjector(listing.Take(2), "root-model.gguf")!.Path);

            Assert.True(GgufSelector.IsProjectorFile("sub/MMPROJ-x.GGUF"));
            Assert.False(GgufSelector.IsProjectorFile("model-mmproj.gguf"));
            Assert.False(GgufSelector.IsProjectorFile("mmproj-x.bin"));
        }

        /// <summary>A local folder's projector is chosen with the same rules and never resolves as the model entry.</summary>
        [Fact]
        public void LocalProjectorDiscoveryAndShardResolution()
        {
            Guid id = Guid.NewGuid();
            string folder = Path.Combine(_Directory, id.ToString());
            Directory.CreateDirectory(folder);
            System.IO.File.WriteAllBytes(Path.Combine(folder, "qwen-vl-Q4_K_M.gguf"), GgufFixture.Create());
            System.IO.File.WriteAllBytes(Path.Combine(folder, "mmproj-qwen-vl-Q8_0.gguf"), new byte[10]);
            System.IO.File.WriteAllBytes(Path.Combine(folder, "mmproj-qwen-vl-f16.gguf"), new byte[20]);

            Assert.Equal(Path.Combine(folder, "qwen-vl-Q4_K_M.gguf"), GgufShards.Resolve(_Directory, id));
            Assert.Equal(Path.Combine(folder, "mmproj-qwen-vl-f16.gguf"), GgufSelector.SelectProjectorPath(Directory.GetFiles(folder)));
            GgufShards.Delete(_Directory, id);
            Assert.False(Directory.Exists(folder));
        }

        /// <summary>Automatic and explicit pulls download one projector into the model folder and count its bytes.</summary>
        [Theory]
        [InlineData("org/vision")]
        [InlineData("https://huggingface.co/org/vision/resolve/" + FakeHuggingFaceServer.Revision + "/vision-Q8_0.gguf")]
        public async Task PullDownloadsPreferredProjectorAndCountsItsBytes(string name)
        {
            byte[] model = GgufFixture.Create();
            byte[] f16 = Enumerable.Repeat((byte)1, 300).ToArray();
            Dictionary<string, byte[]> files = new Dictionary<string, byte[]>
            {
                { "vision-Q4_K_M.gguf", model }, { "vision-Q8_0.gguf", model },
                { "mmproj-vision-Q8_0.gguf", new byte[100] }, { "mmproj-vision-BF16.gguf", new byte[200] },
                { "mmproj-vision-f16.gguf", f16 }, { "README.md", new byte[5] }
            };
            using FakeHuggingFaceServer server = new FakeHuggingFaceServer("org/vision", files);
            using DatabaseDriverBase database = await DatabaseDriverFactory.CreateAndInitializeAsync(new DatabaseSettings { Filename = Path.Combine(_Directory, "registry.db") }, new LoggingModule());
            ModelFileService registry = new ModelFileService(new LoggingModule(), database.Models, _Directory);
            HuggingFaceClient client = new HuggingFaceClient(new LoggingModule(), null!, server.BaseUrl);
            List<ModelPullProgress> reports = new List<ModelPullProgress>();

            ModelFile pulled = await ModelPullService.PullAsync(client, registry, _Directory, name, null, (Action<ModelPullProgress>)(p => { lock (reports) reports.Add(p); }));

            string expectedModel = name == "org/vision" ? "vision-Q4_K_M.gguf" : "vision-Q8_0.gguf";
            Assert.Equal(new[] { expectedModel, "mmproj-vision-f16.gguf" }, server.Downloads.ToArray());
            Assert.Equal(model.Length + f16.Length, pulled.ContentLength);
            string entry = registry.GetFilename(name);
            Assert.Equal(expectedModel, Path.GetFileName(entry));
            string folder = Path.GetDirectoryName(entry)!;
            Assert.Equal(Path.Combine(_Directory, pulled.GUID.ToString()), folder);
            Assert.Equal(f16, System.IO.File.ReadAllBytes(Path.Combine(folder, "mmproj-vision-f16.gguf")));
            Assert.Equal(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(model)), pulled.SHA256Hash);

            Assert.All(reports, r => Assert.Equal(model.Length + f16.Length, r.Total));
            Assert.All(reports, r => Assert.Equal(2, r.FileCount));
            Assert.Contains(reports, r => r.FileIndex == 2 && r.FileName == "mmproj-vision-f16.gguf");
            Assert.Equal(1m, reports.Last().Fraction);
        }

        /// <summary>Naming a projector as the model fails clearly; repositories without projectors pull as before.</summary>
        [Fact]
        public async Task ExplicitProjectorIsRejectedAndTextRepositoriesAreUnchanged()
        {
            byte[] model = GgufFixture.Create();
            Dictionary<string, byte[]> files = new Dictionary<string, byte[]> { { "text-Q4_K_M.gguf", model }, { "mmproj-text-f16.gguf", new byte[3] } };
            using FakeHuggingFaceServer server = new FakeHuggingFaceServer("org/text", files);
            using DatabaseDriverBase database = await DatabaseDriverFactory.CreateAndInitializeAsync(new DatabaseSettings { Filename = Path.Combine(_Directory, "registry.db") }, new LoggingModule());
            ModelFileService registry = new ModelFileService(new LoggingModule(), database.Models, _Directory);
            HuggingFaceClient client = new HuggingFaceClient(new LoggingModule(), null!, server.BaseUrl);

            InvalidDataException error = await Assert.ThrowsAsync<InvalidDataException>(() => ModelPullService.PullAsync(client, registry, _Directory,
                "https://huggingface.co/org/text/resolve/" + FakeHuggingFaceServer.Revision + "/mmproj-text-f16.gguf"));
            Assert.Contains("projector", error.Message);

            files.Remove("mmproj-text-f16.gguf");
            ModelFile pulled = await ModelPullService.PullAsync(client, registry, _Directory, "org/text");
            Assert.Equal(model.Length, pulled.ContentLength);
            Assert.True(System.IO.File.Exists(Path.Combine(_Directory, pulled.GUID.ToString())));
            Assert.False(Directory.Exists(Path.Combine(_Directory, pulled.GUID.ToString())));
        }
    }
}
