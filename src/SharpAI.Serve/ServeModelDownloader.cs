namespace SharpAI.Serve
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Linq;
    using System.Net.Http;
    using System.Text.RegularExpressions;
    using System.Threading;
    using System.Threading.Tasks;
    using SharpAI.Helpers;
    using SharpAI.Hosting;
    using SharpAI.Hosting.HuggingFace;
    using SharpAI.Models;
    using SharpAI.Operations;
    using SharpAI.Services;
    using SyslogLogging;

    /// <summary>
    /// Downloads a Hugging Face model into the models directory (or reuses the cached copy) and points the options at it.
    /// The cache is a registry.json next to the downloaded files, shared with later runs and other processes.
    /// </summary>
    internal static class ServeModelDownloader
    {
        private static readonly Regex _Shard = new Regex(@"-(\d{5})-of-(\d{5})\.gguf$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        internal static async Task ResolveAsync(ServeOptions options, LoggingModule logging, CancellationToken token)
        {
            if (!options.IsRemote) return;
            string storage = options.ModelsDirectory;
            Directory.CreateDirectory(storage);
            string registryName = RegistryName(options.ModelSource, options.Quantizations);
            ModelFileService registry = new ModelFileService(logging, new JsonFileModelRegistry(Path.Combine(storage, "registry.json")), storage);
            ModelFile? cached = registry.GetByName(registryName);
            if (cached != null && !Exists(storage, cached))
            {
                logging.Log(Severity.Warn, "cached files for " + registryName + " are missing; downloading again");
                registry.Delete(cached.GUID);
                cached = null;
            }
            ModelFile model;
            if (cached != null)
            {
                logging.Log(Severity.Info, "using cached " + registryName + " from " + storage);
                model = cached;
            }
            else
            {
                string? hfToken = HuggingFaceToken(options.HuggingFaceToken);
                HuggingFaceClient client = new HuggingFaceClient(logging, hfToken ?? String.Empty);
                string pullName = options.ModelSource;
                if (options.Quantizations.Count > 0) pullName = await SelectQuantizationAsync(client, options.ModelSource, options.Quantizations, token).ConfigureAwait(false);
                logging.Log(Severity.Info, "downloading " + registryName + " into " + storage + (hfToken == null ? "" : " (authenticated)"));
                ServeDownloadProgress progress = new ServeDownloadProgress(logging, options);
                try
                {
                    model = await ModelPullService.PullAsync(client, registry, storage, pullName, null, progress.Report, registryName, token).ConfigureAwait(false);
                }
                catch (HttpRequestException error) when (error.StatusCode == System.Net.HttpStatusCode.Unauthorized || error.StatusCode == System.Net.HttpStatusCode.Forbidden)
                {
                    throw new InvalidOperationException("Hugging Face refused access to " + options.ModelSource + " (" + (int)error.StatusCode!.Value + "). Check the repository name; if it is gated or private, accept its terms on huggingface.co and "
                        + (hfToken == null ? "pass a token with --hf-token, the settings file, HF_TOKEN, or 'huggingface-cli login'." : "check that the token can read it."), error);
                }
                finally { progress.Complete(); }
                logging.Log(Severity.Info, "downloaded " + registryName + " (" + FormatBytes(model.ContentLength) + ")");
            }
            options.UseDownloadedModel(GgufShards.Resolve(storage, model.GUID), registryName);
        }

        internal static string RegistryName(string source, IReadOnlyList<string> quantizations)
        {
            string name = source.Trim().TrimEnd('/');
            ModelPullSource parsed = ModelPullSource.Parse(name);
            if (name.Contains("://", StringComparison.Ordinal))
            {
                name = parsed.Repository;
                if (parsed.FilePath != null) name += "/" + parsed.FilePath;
                if (parsed.Revision != null) name += "@" + parsed.Revision;
            }
            if (quantizations.Count > 0 && parsed.FilePath == null) name += ":" + String.Join(",", quantizations);
            return name;
        }

        internal static string? HuggingFaceToken(string? explicitToken)
        {
            if (!String.IsNullOrWhiteSpace(explicitToken)) return explicitToken.Trim();
            foreach (string variable in new[] { "HF_TOKEN", "HUGGING_FACE_HUB_TOKEN" })
            {
                string? value = Environment.GetEnvironmentVariable(variable);
                if (!String.IsNullOrWhiteSpace(value)) return value.Trim();
            }
            string? hfHome = Environment.GetEnvironmentVariable("HF_HOME");
            string tokenFile = !String.IsNullOrWhiteSpace(hfHome)
                ? Path.Combine(hfHome, "token")
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".cache", "huggingface", "token");
            if (File.Exists(tokenFile))
            {
                string value = File.ReadAllText(tokenFile).Trim();
                if (value.Length > 0) return value;
            }
            return null;
        }

        internal static GgufFileInfo? MatchQuantization(IEnumerable<GgufFileInfo> files, IReadOnlyList<string> quantizations)
        {
            List<GgufFileInfo> candidates = files
                .Where(file => file.Path != null && !GgufSelector.IsProjectorFile(file.Path) && !GgufSelector.IsAuxiliaryFile(file.Path))
                .Where(file => { Match shard = _Shard.Match(file.Path); return !shard.Success || Int32.Parse(shard.Groups[1].Value, CultureInfo.InvariantCulture) == 1; })
                .ToList();
            foreach (string quantization in quantizations)
            {
                Regex token = new Regex(@"(?<![A-Za-z0-9_])" + Regex.Escape(quantization) + @"(?![A-Za-z0-9_])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
                GgufFileInfo? match = candidates
                    .Where(file => token.IsMatch(file.Path))
                    .OrderBy(file => file.Path.Length)
                    .ThenBy(file => file.Path, StringComparer.Ordinal)
                    .FirstOrDefault();
                if (match != null) return match;
            }
            return null;
        }

        private static async Task<string> SelectQuantizationAsync(HuggingFaceClient client, string source, IReadOnlyList<string> quantizations, CancellationToken token)
        {
            ModelPullSource parsed = ModelPullSource.Parse(source);
            if (parsed.FilePath != null) throw new ArgumentException("--quant cannot be combined with a URL that names a GGUF file.");
            HuggingFaceModelMetadata metadata = await client.GetModelMetadata(parsed.Repository, token, parsed.Revision).ConfigureAwait(false);
            if (String.IsNullOrWhiteSpace(metadata.Sha)) throw new InvalidDataException("Repository " + parsed.Repository + " has no immutable revision.");
            List<GgufFileInfo> files = await client.GetGgufFilesAsync(parsed.Repository, token, metadata.Sha).ConfigureAwait(false) ?? new List<GgufFileInfo>();
            GgufFileInfo? match = MatchQuantization(files, quantizations);
            if (match == null)
            {
                List<string> available = files
                    .Where(file => file.Path != null && !GgufSelector.IsProjectorFile(file.Path) && !GgufSelector.IsAuxiliaryFile(file.Path))
                    .Select(file => Path.GetFileName(file.Path))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(file => file, StringComparer.OrdinalIgnoreCase)
                    .ToList();
                throw new ArgumentException("Repository " + parsed.Repository + " has no GGUF matching --quant " + String.Join(",", quantizations) + ". Available: " + (available.Count == 0 ? "none" : String.Join(", ", available)));
            }
            string escapedPath = String.Join("/", match.Path.Split('/').Select(Uri.EscapeDataString));
            return "https://huggingface.co/" + parsed.Repository + "/resolve/" + metadata.Sha + "/" + escapedPath;
        }

        private static bool Exists(string storage, ModelFile model)
        {
            try { return File.Exists(GgufShards.Resolve(storage, model.GUID)); }
            catch (InvalidDataException) { return false; }
        }

        internal static string FormatBytes(long bytes)
        {
            string[] units = new[] { "B", "KB", "MB", "GB", "TB" };
            double value = bytes;
            int unit = 0;
            while (value >= 1024 && unit < units.Length - 1) { value /= 1024; unit++; }
            return value.ToString(unit == 0 ? "0" : "0.0", CultureInfo.InvariantCulture) + " " + units[unit];
        }
    }
}
