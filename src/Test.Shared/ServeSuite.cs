namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text.Json.Nodes;
    using System.Threading.Tasks;
    using SharpAI.Hosting.HuggingFace;
    using SharpAI.Models;
    using SharpAI.Serve;
    using SharpAI.Services;
    using SharpAI.Serialization;
    using SharpAI.Models.OpenAI;
    using Touchstone.Core;

    /// <summary>Standalone serving argument and generation-default contracts.</summary>
    public static class ServeSuite
    {
        /// <summary>Build deterministic tests without loading a native model.</summary>
        public static TestSuiteDescriptor Build()
        {
            return new TestSuiteDescriptor("Serve", "Standalone serving", new[]
            {
                new TestCaseDescriptor("Serve", "Help", "Help and version need no files or model", token =>
                {
                    TestAssert.True(ServeOptions.Parse(Array.Empty<string>()).Help, "no arguments show help");
                    TestAssert.True(ServeOptions.Parse(new[] { "serve", "--help" }).Help, "serve help");
                    TestAssert.True(ServeOptions.Parse(new[] { "--version" }).Version, "version");
                    TestAssert.True(ServeOptions.Parse(new[] { "/?" }).Help, "Windows-style help alias");
                    return Task.CompletedTask;
                }),
                new TestCaseDescriptor("Serve", "Options", "Paths and explicit runtime arguments are portable", token => WithModel(path =>
                {
                    ServeOptions options = ServeOptions.Parse(new[] { "serve", path, "--host", "localhost", "--port=8123", "--served-model-name", "assistant", "--backend", "cpu", "--gpu-layers", "all", "--seed", "-12", "--parallel", "4" });
                    TestAssert.Equal(Path.GetFullPath(path), options.ModelPath);
                    TestAssert.Equal("127.0.0.1", options.Host); TestAssert.Equal(8123, options.Port);
                    TestAssert.Equal("assistant", options.ModelName); TestAssert.Equal("-1", options.GpuLayers);
                    TestAssert.Equal(-12, options.Seed!.Value); TestAssert.Equal(4, options.Parallel);
                    TestAssert.Equal("text", options.LogFormat); TestAssert.Equal("standard", options.LogDetail);
                    ServeOptions detailed = ServeOptions.Parse(new[] { "serve", path, "--log-format=json", "--log-detail", "detailed" });
                    TestAssert.Equal("json", detailed.LogFormat); TestAssert.Equal("detailed", detailed.LogDetail);
                    TestAssert.Equal(2048, options.MaxTokens); TestAssert.True(options.LogFile == null, "no default log files");
                })),
                new TestCaseDescriptor("Serve", "Invalid", "Invalid arguments fail before native initialization", token => WithModel(path =>
                {
                    foreach (string[] extra in new[] { new[] { "--port", "0" }, new[] { "--port", "65536" }, new[] { "--max-tokens", "0" }, new[] { "--temperature", "NaN" }, new[] { "--parallel", "0" }, new[] { "--backend", "other" }, new[] { "--log-format", "pretty" }, new[] { "--log-detail", "everything" }, new[] { "--port", "8001", "--port", "8002" }, new[] { "--served-model-name", "bad\tname" }, new[] { "--unknown", "x" }, new[] { "extra.gguf" } })
                    {
                        string[] arguments = new string[extra.Length + 2]; arguments[0] = "serve"; arguments[1] = path; Array.Copy(extra, 0, arguments, 2, extra.Length);
                        bool rejected = false; try { ServeOptions.Parse(arguments); } catch (ArgumentException) { rejected = true; }
                        TestAssert.True(rejected, "reject " + String.Join(" ", extra));
                    }
                })),
                new TestCaseDescriptor("Serve", "Remote", "Repository IDs and URLs select a download into the models directory", token =>
                {
                    ServeOptions options = ServeOptions.Parse(new[] { "serve", "unsloth/Qwen3-8B-GGUF", "--quant", "q4_k_m,Q8_0", "--models-dir", "cache", "--hf-token", "hf_test" });
                    TestAssert.True(options.IsRemote, "repository ID is remote");
                    TestAssert.Equal("unsloth/Qwen3-8B-GGUF", options.ModelSource);
                    TestAssert.Equal(Path.GetFullPath("cache"), options.ModelsDirectory);
                    TestAssert.Equal("hf_test", options.HuggingFaceToken!);
                    TestAssert.Equal("Q4_K_M,Q8_0", String.Join(",", options.Quantizations));
                    TestAssert.Equal(String.Empty, options.ModelName);
                    ServeOptions url = ServeOptions.Parse(new[] { "serve", "https://huggingface.co/Qwen/Qwen3-0.6B-GGUF/tree/main" });
                    TestAssert.True(url.IsRemote, "tree URL is remote");
                    TestAssert.Equal(Path.Combine(ServeOptions.DefaultModelsDirectory()), url.ModelsDirectory);
                    TestAssert.True(url.ModelsDirectory.EndsWith(Path.Combine(".sharpai", "models"), StringComparison.Ordinal) || Environment.GetEnvironmentVariable("SHARPAI_HOME") != null, "default cache is ~/.sharpai/models");
                    ServeOptions named = ServeOptions.Parse(new[] { "serve", "Qwen/Qwen3-0.6B-GGUF", "--served-model-name", "qwen" });
                    named.UseDownloadedModel("/tmp/x.gguf", "Qwen/Qwen3-0.6B-GGUF");
                    TestAssert.Equal("qwen", named.ModelName);
                    ServeOptions unnamed = ServeOptions.Parse(new[] { "serve", "Qwen/Qwen3-0.6B-GGUF" });
                    unnamed.UseDownloadedModel("/tmp/x.gguf", "Qwen/Qwen3-0.6B-GGUF");
                    TestAssert.Equal("Qwen/Qwen3-0.6B-GGUF", unnamed.ModelName);
                    TestAssert.Equal("/tmp/x.gguf", unnamed.ModelPath);
                    foreach (string[] invalid in new[] { new[] { "serve", "not-a-repo" }, new[] { "serve", "./missing.gguf" }, new[] { "serve", "missing.gguf" }, new[] { "serve", "http://huggingface.co/a/b" }, new[] { "serve", "a/b", "--quant", "Q4 K" }, new[] { "serve" }, new[] { "serve", "a/b", "c/d" } })
                    {
                        bool rejected = false; try { ServeOptions.Parse(invalid); } catch (ArgumentException) { rejected = true; }
                        TestAssert.True(rejected, "reject " + String.Join(" ", invalid));
                    }
                    return Task.CompletedTask;
                }),
                new TestCaseDescriptor("Serve", "LocalQuant", "--quant is refused for a local file", token => WithModel(path =>
                {
                    bool rejected = false; try { ServeOptions.Parse(new[] { "serve", path, "--quant", "Q4_K_M" }); } catch (ArgumentException) { rejected = true; }
                    TestAssert.True(rejected, "quant with a local file");
                })),
                new TestCaseDescriptor("Serve", "Settings", "A settings file supplies options, command-line flags override it, and relative paths follow the file", token =>
                {
                    string directory = Path.Combine(Path.GetTempPath(), "sharpai-settings-" + Guid.NewGuid().ToString("N"));
                    Directory.CreateDirectory(directory);
                    try
                    {
                        string settings = Path.Combine(directory, "serve.json");
                        File.WriteAllText(settings, "{\n  // comment\n  \"model\": \"unsloth/Qwen3-8B-GGUF\",\n  \"modelsDir\": \"./models\",\n  \"port\": 9001,\n  \"context_size\": 4096,\n  \"quant\": [\"Q5_K_M\"],\n  \"quiet\": true,\n  \"temperature\": 0.3,\n}");
                        ServeOptions options = ServeOptions.Parse(new[] { "serve", "--settings", settings, "--port", "9002" });
                        TestAssert.Equal("unsloth/Qwen3-8B-GGUF", options.ModelSource);
                        TestAssert.Equal(Path.Combine(directory, "models"), options.ModelsDirectory);
                        TestAssert.Equal(9002, options.Port);
                        TestAssert.Equal(4096, options.ContextSize);
                        TestAssert.Equal("Q5_K_M", String.Join(",", options.Quantizations));
                        TestAssert.True(options.Quiet, "quiet from settings");
                        TestAssert.Equal(0.3f, options.Temperature);
                        ServeOptions overridden = ServeOptions.Parse(new[] { "serve", "Qwen/Qwen3-0.6B-GGUF", "--settings=" + settings, "--quant", "Q8_0" });
                        TestAssert.Equal("Qwen/Qwen3-0.6B-GGUF", overridden.ModelSource);
                        TestAssert.Equal("Q8_0", String.Join(",", overridden.Quantizations));
                        string local = Path.Combine(directory, "local.gguf");
                        File.WriteAllText(local, "x");
                        File.WriteAllText(settings, "{ \"model\": \"local.gguf\" }");
                        ServeOptions file = ServeOptions.Parse(new[] { "serve", "--settings", settings });
                        TestAssert.True(!file.IsRemote, "relative local model");
                        TestAssert.Equal(local, file.ModelPath);
                        TestAssert.Equal("local", file.ModelName);
                        foreach (string invalid in new[] { "{ \"model\": \"a/b\", \"bogus\": 1 }", "[]", "{ \"model\": \"a/b\", \"port\": {} }", "not json", "{ \"model\": \"a/b\", \"quiet\": \"yes\" }" })
                        {
                            File.WriteAllText(settings, invalid);
                            bool rejected = false; try { ServeOptions.Parse(new[] { "serve", "--settings", settings }); } catch (ArgumentException) { rejected = true; }
                            TestAssert.True(rejected, "reject settings " + invalid);
                        }
                        bool missing = false; try { ServeOptions.Parse(new[] { "serve", "a/b", "--settings", Path.Combine(directory, "absent.json") }); } catch (ArgumentException) { missing = true; }
                        TestAssert.True(missing, "missing settings file");
                        TestAssert.Equal("context-size", ServeSettingsFile.Normalize("ContextSize"));
                        TestAssert.Equal("hf-token", ServeSettingsFile.Normalize("huggingFaceToken"));
                        TestAssert.Equal("models-dir", ServeSettingsFile.Normalize("models_directory"));
                    }
                    finally { Directory.Delete(directory, true); }
                    return Task.CompletedTask;
                }),
                new TestCaseDescriptor("Serve", "Download", "Registry names, quantization matching, and token discovery", token =>
                {
                    TestAssert.Equal("unsloth/Qwen3-8B-GGUF", ServeModelDownloader.RegistryName("unsloth/Qwen3-8B-GGUF", new List<string>()));
                    TestAssert.Equal("unsloth/Qwen3-8B-GGUF:Q4_K_M", ServeModelDownloader.RegistryName("unsloth/Qwen3-8B-GGUF", new List<string> { "Q4_K_M" }));
                    TestAssert.Equal("Qwen/Qwen3-0.6B-GGUF@v2", ServeModelDownloader.RegistryName("https://huggingface.co/Qwen/Qwen3-0.6B-GGUF/tree/v2", new List<string>()));
                    TestAssert.Equal("Qwen/Qwen3-0.6B-GGUF/Qwen3-0.6B-Q8_0.gguf@main", ServeModelDownloader.RegistryName("https://huggingface.co/Qwen/Qwen3-0.6B-GGUF/resolve/main/Qwen3-0.6B-Q8_0.gguf", new List<string> { "Q4_K_M" }));
                    List<GgufFileInfo> files = new List<GgufFileInfo>
                    {
                        new GgufFileInfo { Path = "mmproj-Q4_K_M.gguf" },
                        new GgufFileInfo { Path = "Model-UD-Q4_K_M.gguf" },
                        new GgufFileInfo { Path = "Model-Q4_K_M.gguf" },
                        new GgufFileInfo { Path = "Model-Q4_K.gguf" },
                        new GgufFileInfo { Path = "BF16/Model-BF16-00002-of-00002.gguf" },
                        new GgufFileInfo { Path = "BF16/Model-BF16-00001-of-00002.gguf" }
                    };
                    TestAssert.Equal("Model-Q4_K_M.gguf", ServeModelDownloader.MatchQuantization(files, new List<string> { "Q4_K_M" })!.Path);
                    TestAssert.Equal("Model-Q4_K.gguf", ServeModelDownloader.MatchQuantization(files, new List<string> { "Q4_K" })!.Path);
                    TestAssert.Equal("Model-UD-Q4_K_M.gguf", ServeModelDownloader.MatchQuantization(files, new List<string> { "UD-Q4_K_M" })!.Path);
                    TestAssert.Equal("BF16/Model-BF16-00001-of-00002.gguf", ServeModelDownloader.MatchQuantization(files, new List<string> { "IQ2_XXS", "bf16" })!.Path);
                    TestAssert.True(ServeModelDownloader.MatchQuantization(files, new List<string> { "Q2_K" }) == null, "no match");
                    TestAssert.Equal("hf_explicit", ServeModelDownloader.HuggingFaceToken(" hf_explicit ")!);
                    return Task.CompletedTask;
                }),
                new TestCaseDescriptor("Serve", "Registry", "The JSON model registry persists, deduplicates by name, and shares state between instances", token =>
                {
                    string directory = Path.Combine(Path.GetTempPath(), "sharpai-registry-" + Guid.NewGuid().ToString("N"));
                    try
                    {
                        string path = Path.Combine(directory, "registry.json");
                        JsonFileModelRegistry first = new JsonFileModelRegistry(path);
                        TestAssert.True(first.GetByName("a/b") == null, "empty registry");
                        ModelFile model = new ModelFile { Name = "a/b", ContentLength = 10 };
                        TestAssert.Equal(model.GUID, first.Add(model).GUID);
                        TestAssert.Equal(model.GUID, first.Add(new ModelFile { Name = "a/b" }).GUID);
                        first.Add(new ModelFile { Name = "c/d", ContentLength = 5 });
                        JsonFileModelRegistry second = new JsonFileModelRegistry(path);
                        TestAssert.Equal(10L, second.GetByName("a/b")!.ContentLength);
                        TestAssert.True(second.ExistsByGuid(model.GUID), "exists");
                        TestAssert.Equal(2, second.GetMany(new List<Guid> { model.GUID, Guid.NewGuid(), second.GetByName("c/d")!.GUID }).Count);
                        EnumerationResult<ModelFile> page = second.Enumerate(new EnumerationQuery { PageSize = 1, Order = EnumerationOrderEnum.SizeAscending });
                        TestAssert.Equal("c/d", page.Objects[0].Name);
                        TestAssert.Equal(2L, page.TotalRecords);
                        TestAssert.True(!page.EndOfResults, "more results");
                        model.ContentLength = 20;
                        second.Update(model);
                        TestAssert.Equal(20L, first.GetByGuid(model.GUID)!.ContentLength);
                        first.Delete(model.GUID);
                        TestAssert.True(second.GetByName("a/b") == null, "deleted");
                        TestAssert.True(!File.Exists(path + ".lock"), "lock released");
                        bool missing = false; try { second.Update(new ModelFile { Name = "x/y" }); } catch (KeyNotFoundException) { missing = true; }
                        TestAssert.True(missing, "update requires an existing model");
                    }
                    finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
                    return Task.CompletedTask;
                }),
                new TestCaseDescriptor("Serve", "Defaults", "CLI defaults fill missing fields and preserve request overrides", token => WithModel(path =>
                {
                    ServeOptions options = ServeOptions.Parse(new[] { "serve", path, "--max-tokens", "64", "--temperature", "0.2", "--seed", "7" });
                    Serializer serializer = new Serializer();
                    OpenAIGenerateCompletionRequest request = ServeRequestDefaults.Read<OpenAIGenerateCompletionRequest>("{\"model\":\"test\",\"prompt\":\"Hello\"}", "/v1/completions", options, serializer);
                    JsonNode data = JsonNode.Parse(serializer.SerializeJson(request))!;
                    TestAssert.Equal(64, data["max_tokens"]!.GetValue<int>());
                    request = ServeRequestDefaults.Read<OpenAIGenerateCompletionRequest>("{\"model\":\"test\",\"prompt\":\"Hello\",\"max_tokens\":8,\"temperature\":0}", "/v1/completions", options, serializer);
                    data = JsonNode.Parse(serializer.SerializeJson(request))!; TestAssert.Equal(8, data["max_tokens"]!.GetValue<int>());
                    TestAssert.Equal(0f, data["temperature"]!.GetValue<float>());
                    foreach (string invalid in new[] { "[]", "{}", "{\"model\":\"test\",\"messages\":[]}" })
                    {
                        bool rejected = false; try { ServeRequestDefaults.Read<OpenAIGenerateChatCompletionRequest>(invalid, "/v1/chat/completions", options, serializer); } catch (System.Text.Json.JsonException) { rejected = true; }
                        TestAssert.True(rejected, "invalid JSON request rejected");
                    }
                }))
            });
        }
        private static Task WithModel(Action<string> action)
        {
            string path = Path.GetTempFileName();
            try { action(path); } finally { File.Delete(path); }
            return Task.CompletedTask;
        }
    }
}
