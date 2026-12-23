namespace SharpAI.Serve
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Linq;
    using System.Net;
    using System.Text.RegularExpressions;
    using SharpAI.Operations;

    internal sealed class ServeOptions
    {
        internal string ModelPath { get; private set; } = String.Empty;
        internal string Host { get; private set; } = "127.0.0.1";
        internal int Port { get; private set; } = 8000;
        internal string ModelName { get; private set; } = String.Empty;
        internal string Api { get; private set; } = "both";
        internal string Backend { get; private set; } = "auto";
        internal int ContextSize { get; private set; }
        internal int MaxTokens { get; private set; } = 2048;
        internal int Threads { get; private set; }
        internal int BatchThreads { get; private set; }
        internal string GpuLayers { get; private set; } = "auto";
        internal int MainGpu { get; private set; }
        internal int Parallel { get; private set; } = 1;
        internal float Temperature { get; private set; } = 0.6f;
        internal int? Seed { get; private set; }
        internal string? ChatTemplatePath { get; private set; }
        internal string? ProjectorPath { get; private set; }
        internal string? LogFile { get; private set; }
        internal string LogLevel { get; private set; } = "debug";
        internal string? NativeLibrary { get; private set; }
        internal string LogFormat { get; private set; } = "text";
        internal string LogDetail { get; private set; } = "standard";
        internal bool Quiet { get; private set; }
        internal string ModelSource { get; private set; } = String.Empty;
        internal bool IsRemote { get; private set; }
        internal string ModelsDirectory { get; private set; } = DefaultModelsDirectory();
        internal string? HuggingFaceToken { get; private set; }
        internal List<string> Quantizations { get; } = new List<string>();
        internal string? SettingsPath { get; private set; }
        private bool _ExplicitName;
        internal bool Help { get; private set; }
        internal bool Version { get; private set; }

        internal static ServeOptions Parse(string[] args)
        {
            ServeOptions result = new ServeOptions();
            if (args.Length == 0 || Array.Exists(args, value => value is "--help" or "-h" or "/?") || args.Length == 1 && args[0] == "usage" || args.Length == 2 && args[0] == "serve" && args[1] == "usage")
            { result.Help = true; return result; }
            if (args.Length == 1 && args[0] == "--version") { result.Version = true; return result; }
            if (args[0] != "serve") throw new ArgumentException("Expected 'serve <model>'. Use 'sharpai --help'.");
            List<string> cli = new List<string>();
            for (int index = 1; index < args.Length; index++)
            {
                string argument = args[index];
                if (argument == "--") { for (int rest = index; rest < args.Length; rest++) cli.Add(args[rest]); break; }
                if (argument.StartsWith("--settings=", StringComparison.Ordinal) || argument == "--settings")
                {
                    if (result.SettingsPath != null) throw new ArgumentException("Repeated option: --settings");
                    string value = argument == "--settings"
                        ? (++index < args.Length && !args[index].StartsWith("--", StringComparison.Ordinal) ? args[index] : throw new ArgumentException("A value is required for --settings."))
                        : argument.Substring("--settings=".Length);
                    if (String.IsNullOrWhiteSpace(value)) throw new ArgumentException("A nonempty value is required for --settings.");
                    result.SettingsPath = Path.GetFullPath(ServeSettingsFile.ExpandHome(value));
                    continue;
                }
                cli.Add(argument);
            }
            string? fileModel = result.SettingsPath != null ? result.Apply(ServeSettingsFile.Load(result.SettingsPath), "settings file") : null;
            string? cliModel = result.Apply(cli, "command line");
            string? model = cliModel ?? fileModel;
            if (String.IsNullOrWhiteSpace(model)) throw new ArgumentException("A model is required: a local GGUF file, a Hugging Face repository ID (organization/name), or a Hugging Face URL.");
            result.ResolveModel(model);
            if (result.ModelName.Length > 256 || Array.Exists(result.ModelName.ToCharArray(), Char.IsControl)) throw new ArgumentException("Model name must be at most 256 characters without control separators.");
            if (result.ChatTemplatePath != null && !File.Exists(result.ChatTemplatePath)) throw new ArgumentException("Chat template file does not exist: " + result.ChatTemplatePath);
            if (result.ProjectorPath != null && !File.Exists(result.ProjectorPath)) throw new ArgumentException("Projector file does not exist: " + result.ProjectorPath);
            if (result.NativeLibrary != null && !File.Exists(result.NativeLibrary)) throw new ArgumentException("Native library file does not exist: " + result.NativeLibrary);
            if (result.NativeLibrary != null && result.Backend == "auto") throw new ArgumentException("--native-library requires an explicit --backend.");
            return result;
        }

        internal void UseDownloadedModel(string path, string defaultName)
        {
            ModelPath = path;
            if (!_ExplicitName) ModelName = defaultName;
        }

        internal static string DefaultModelsDirectory()
        {
            string? home = Environment.GetEnvironmentVariable("SHARPAI_HOME");
            if (String.IsNullOrWhiteSpace(home)) home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".sharpai");
            return Path.GetFullPath(Path.Combine(ServeSettingsFile.ExpandHome(home), "models"));
        }

        private string? Apply(List<string> args, string origin)
        {
            HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
            bool positionalOnly = false;
            string? model = null;
            for (int index = 0; index < args.Count; index++)
            {
                string argument = args[index];
                if (!positionalOnly && argument == "--") { positionalOnly = true; continue; }
                if (positionalOnly || !argument.StartsWith("-", StringComparison.Ordinal))
                {
                    if (model != null) throw new ArgumentException("Exactly one model is required (" + origin + ").");
                    model = argument;
                    continue;
                }
                int equals = argument.IndexOf('=');
                string option = equals < 0 ? argument : argument.Substring(0, equals);
                if (!seen.Add(option)) throw new ArgumentException("Repeated option: " + option);
                if (option == "--quiet" && equals < 0) { Quiet = true; continue; }
                string value;
                if (equals >= 0) value = argument.Substring(equals + 1);
                else if (++index < args.Count && !args[index].StartsWith("--", StringComparison.Ordinal)) value = args[index];
                else throw new ArgumentException("A value is required for " + option + ".");
                if (String.IsNullOrWhiteSpace(value)) throw new ArgumentException("A nonempty value is required for " + option + ".");
                switch (option)
                {
                    case "--host":
                        if (value != "localhost" && !IPAddress.TryParse(value, out IPAddress? address)) throw new ArgumentException("--host must be an IP address or localhost.");
                        Host = value == "localhost" ? "127.0.0.1" : value; break;
                    case "--port": Port = Number(option, value, 1, 65535); break;
                    case "--served-model-name": ModelName = value; _ExplicitName = true; break;
                    case "--api": Api = Choice(option, value, "ollama", "openai", "both"); break;
                    case "--backend": Backend = Choice(option, value, "auto", "cpu", "cuda", "metal"); break;
                    case "--context-size": ContextSize = Number(option, value, 1, Int32.MaxValue); break;
                    case "--max-tokens": MaxTokens = Number(option, value, 1, Int32.MaxValue); break;
                    case "--threads": Threads = Number(option, value, 1, Int32.MaxValue); break;
                    case "--batch-threads": BatchThreads = Number(option, value, 1, Int32.MaxValue); break;
                    case "--gpu-layers": GpuLayers = value == "all" ? "-1" : Number(option, value, 0, Int32.MaxValue).ToString(CultureInfo.InvariantCulture); break;
                    case "--main-gpu": MainGpu = Number(option, value, 0, Int32.MaxValue); break;
                    case "--parallel": Parallel = Number(option, value, 1, 1024); break;
                    case "--temperature":
                        if (!Single.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out float temperature) || !Single.IsFinite(temperature) || temperature < 0 || temperature > 2) throw new ArgumentException("--temperature must be between 0 and 2.");
                        Temperature = temperature; break;
                    case "--seed": Seed = Number(option, value, Int32.MinValue, Int32.MaxValue); break;
                    case "--chat-template": ChatTemplatePath = FullPath(value); break;
                    case "--mmproj": ProjectorPath = FullPath(value); break;
                    case "--native-library": NativeLibrary = FullPath(value); break;
                    case "--log-file": LogFile = FullPath(value); break;
                    case "--log-format": LogFormat = Choice(option, value, "text", "json"); break;
                    case "--log-detail": LogDetail = Choice(option, value, "off", "minimal", "standard", "detailed"); break;
                    case "--log-level": LogLevel = Choice(option, value, "debug", "info", "warning", "error"); break;
                    case "--models-dir": ModelsDirectory = FullPath(value); break;
                    case "--hf-token": HuggingFaceToken = value.Trim(); break;
                    case "--quant":
                        Quantizations.Clear();
                        foreach (string item in value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                        {
                            if (!Regex.IsMatch(item, "^[A-Za-z0-9][A-Za-z0-9_.-]{0,63}$")) throw new ArgumentException("--quant must be a comma-separated list of quantization names such as Q4_K_M.");
                            if (!Quantizations.Contains(item, StringComparer.OrdinalIgnoreCase)) Quantizations.Add(item.ToUpperInvariant());
                        }
                        if (Quantizations.Count == 0) throw new ArgumentException("--quant must name at least one quantization.");
                        break;
                    default: throw new ArgumentException("Unknown option: " + option);
                }
            }
            return model;
        }

        private void ResolveModel(string model)
        {
            string trimmed = model.Trim();
            string expanded = ServeSettingsFile.ExpandHome(trimmed);
            if (!trimmed.Contains("://", StringComparison.Ordinal))
            {
                string full = Path.GetFullPath(expanded);
                if (File.Exists(full))
                {
                    if (Quantizations.Count > 0) throw new ArgumentException("--quant applies only when downloading a model; " + full + " is a local file.");
                    ModelSource = full;
                    ModelPath = full;
                    if (ModelName.Length == 0) ModelName = Path.GetFileNameWithoutExtension(full);
                    return;
                }
                bool pathLike = Path.IsPathRooted(expanded) || expanded.StartsWith("./", StringComparison.Ordinal) || expanded.StartsWith("../", StringComparison.Ordinal)
                    || expanded.StartsWith(".\\", StringComparison.Ordinal) || expanded.Contains('\\') || expanded.EndsWith(".gguf", StringComparison.OrdinalIgnoreCase) || trimmed.StartsWith("~", StringComparison.Ordinal);
                if (pathLike) throw new ArgumentException("Model file does not exist: " + full);
            }
            try { ModelPullSource.Parse(trimmed); }
            catch (ArgumentException error)
            {
                throw new ArgumentException("Model must be a local GGUF file, a Hugging Face repository ID (organization/name), or a Hugging Face URL. " + Regex.Replace(error.Message, @"\s*\(Parameter '[^']*'\)$", ""));
            }
            ModelSource = trimmed;
            IsRemote = true;
        }

        private static string FullPath(string value)
        {
            return Path.GetFullPath(ServeSettingsFile.ExpandHome(value));
        }

        private static int Number(string option, string value, int minimum, int maximum)
        {
            if (!Int32.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int number) || number < minimum || number > maximum) throw new ArgumentException(option + " must be an integer from " + minimum + " through " + maximum + ".");
            return number;
        }
        private static string Choice(string option, string value, params string[] choices)
        {
            if (Array.IndexOf(choices, value) < 0) throw new ArgumentException(option + " must be one of: " + String.Join(", ", choices) + ".");
            return value;
        }
    }
}
