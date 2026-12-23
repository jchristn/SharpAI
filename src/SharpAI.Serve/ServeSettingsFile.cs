namespace SharpAI.Serve
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Text;
    using System.Text.Json;

    /// <summary>
    /// Reads a <c>--settings</c> JSON file and turns it into the same <c>--option=value</c> arguments the command line
    /// accepts, so both share one set of validation and command-line options override the file. Keys are option names
    /// without the leading dashes (<c>"context-size"</c>; <c>contextSize</c>, <c>ContextSize</c> and
    /// <c>context_size</c> are accepted too), plus <c>"model"</c> for the model argument. Relative paths are resolved
    /// against the settings file's directory.
    /// </summary>
    internal static class ServeSettingsFile
    {
        private static readonly HashSet<string> _PathOptions = new HashSet<string>(StringComparer.Ordinal)
        {
            "models-dir", "chat-template", "mmproj", "native-library", "log-file"
        };

        private static readonly HashSet<string> _Known = new HashSet<string>(StringComparer.Ordinal)
        {
            "model", "host", "port", "served-model-name", "api", "backend", "context-size", "max-tokens", "threads",
            "batch-threads", "gpu-layers", "main-gpu", "parallel", "temperature", "seed", "chat-template", "mmproj",
            "native-library", "log-file", "log-format", "log-detail", "log-level", "quiet", "models-dir", "hf-token", "quant"
        };

        internal static List<string> Load(string path)
        {
            if (!File.Exists(path)) throw new ArgumentException("Settings file does not exist: " + path);
            string directory = Path.GetDirectoryName(Path.GetFullPath(path)) ?? Directory.GetCurrentDirectory();
            JsonDocument document;
            try { document = JsonDocument.Parse(File.ReadAllText(path), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }); }
            catch (JsonException error) { throw new ArgumentException("Settings file " + path + " is not valid JSON: " + error.Message); }
            using (document)
            {
                if (document.RootElement.ValueKind != JsonValueKind.Object) throw new ArgumentException("Settings file " + path + " must contain a JSON object.");
                List<string> arguments = new List<string>();
                string? model = null;
                foreach (JsonProperty property in document.RootElement.EnumerateObject())
                {
                    string key = Normalize(property.Name);
                    if (!_Known.Contains(key)) throw new ArgumentException("Unknown setting '" + property.Name + "' in " + path + ".");
                    if (property.Value.ValueKind == JsonValueKind.Null) continue;
                    if (key == "quiet")
                    {
                        if (property.Value.ValueKind != JsonValueKind.True && property.Value.ValueKind != JsonValueKind.False)
                            throw new ArgumentException("Setting 'quiet' must be true or false.");
                        if (property.Value.GetBoolean()) arguments.Add("--quiet");
                        continue;
                    }
                    string value = Value(property, key);
                    if (key == "model") { model = ResolveModel(value, directory); continue; }
                    if (_PathOptions.Contains(key)) value = Path.GetFullPath(Path.Combine(directory, ExpandHome(value)));
                    arguments.Add("--" + key + "=" + value);
                }
                if (model != null) { arguments.Add("--"); arguments.Add(model); }
                return arguments;
            }
        }

        internal static string Normalize(string name)
        {
            StringBuilder builder = new StringBuilder();
            string trimmed = name.Trim().TrimStart('-');
            for (int index = 0; index < trimmed.Length; index++)
            {
                char character = trimmed[index];
                if (character == '_' || character == ' ') { builder.Append('-'); continue; }
                if (Char.IsUpper(character))
                {
                    if (index > 0 && builder.Length > 0 && builder[builder.Length - 1] != '-') builder.Append('-');
                    builder.Append(Char.ToLowerInvariant(character));
                    continue;
                }
                builder.Append(character);
            }
            string result = builder.ToString();
            if (result == "hf-token" || result == "hugging-face-token" || result == "huggingface-token") return "hf-token";
            if (result == "models-directory") return "models-dir";
            if (result == "quantization") return "quant";
            return result;
        }

        internal static string ExpandHome(string path)
        {
            if (path == "~") return Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (path.StartsWith("~/", StringComparison.Ordinal) || path.StartsWith("~\\", StringComparison.Ordinal))
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), path.Substring(2));
            return path;
        }

        private static string Value(JsonProperty property, string key)
        {
            switch (property.Value.ValueKind)
            {
                case JsonValueKind.String: return property.Value.GetString() ?? String.Empty;
                case JsonValueKind.Number: return property.Value.GetRawText();
                case JsonValueKind.True: return "true";
                case JsonValueKind.False: return "false";
                case JsonValueKind.Array when key == "quant":
                    List<string> items = new List<string>();
                    foreach (JsonElement item in property.Value.EnumerateArray())
                    {
                        if (item.ValueKind != JsonValueKind.String) throw new ArgumentException("Setting 'quant' must be a string or an array of strings.");
                        items.Add(item.GetString() ?? String.Empty);
                    }
                    return String.Join(",", items);
                default: throw new ArgumentException("Setting '" + property.Name + "' must be a string, number, or boolean.");
            }
        }

        private static string ResolveModel(string value, string directory)
        {
            string expanded = ExpandHome(value);
            if (expanded.Contains("://", StringComparison.Ordinal)) return value;
            string candidate = Path.GetFullPath(Path.Combine(directory, expanded));
            if (File.Exists(candidate) || Path.IsPathRooted(expanded) || expanded.EndsWith(".gguf", StringComparison.OrdinalIgnoreCase)) return candidate;
            return value;
        }
    }
}
