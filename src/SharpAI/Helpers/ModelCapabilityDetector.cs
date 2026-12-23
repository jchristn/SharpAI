namespace SharpAI.Helpers
{
    using System;
    using System.Collections.Concurrent;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Linq;

    /// <summary>
    /// Derives Ollama-style capability names (<c>completion</c>, <c>embedding</c>, <c>tools</c>, <c>insert</c>,
    /// <c>vision</c>, <c>audio</c>, <c>thinking</c>) from GGUF metadata without loading weights, and locates a
    /// model's multimodal projector (<c>mmproj*</c>) file. File-based detection is cached per file path, size,
    /// and modification time. Thread-safe.
    /// </summary>
    public static class ModelCapabilityDetector
    {
        #region Public-Members

        /// <summary>Text generation.</summary>
        public const string Completion = "completion";

        /// <summary>Embedding generation.</summary>
        public const string Embedding = "embedding";

        /// <summary>Tool (function) calling, detected from the chat template.</summary>
        public const string Tools = "tools";

        /// <summary>Fill-in-the-middle (prompt plus suffix) completion.</summary>
        public const string Insert = "insert";

        /// <summary>Image input through a multimodal projector.</summary>
        public const string Vision = "vision";

        /// <summary>Audio input through a multimodal projector.</summary>
        public const string Audio = "audio";

        /// <summary>Reasoning (thinking) output, detected from the chat template.</summary>
        public const string Thinking = "thinking";

        /// <summary>File-name prefix identifying multimodal projector GGUF files (case-insensitive).</summary>
        public const string ProjectorFilePrefix = "mmproj";

        #endregion

        #region Private-Members

        private const int _MaxCacheEntries = 1024;
        private static readonly ConcurrentDictionary<string, ModelCapabilityInfo> _Cache =
            new ConcurrentDictionary<string, ModelCapabilityInfo>(StringComparer.Ordinal);

        #endregion

        #region Public-Methods

        /// <summary>
        /// Capability names implied by the completion and embedding flags alone, without reading files.
        /// </summary>
        /// <param name="completions">Model supports text generation.</param>
        /// <param name="embeddings">Model supports embeddings.</param>
        /// <returns>New list; never null.</returns>
        public static List<string> Basic(bool completions, bool embeddings)
        {
            List<string> ret = new List<string>();
            if (completions) ret.Add(Completion);
            if (embeddings) ret.Add(Embedding);
            return ret;
        }

        /// <summary>
        /// Find the multimodal projector file in a model directory: the first file (ordinal order) whose name starts
        /// with <see cref="ProjectorFilePrefix"/> and ends with <c>.gguf</c>, case-insensitive.
        /// </summary>
        /// <param name="modelDirectory">Directory holding the model's files (for registered models,
        /// <c>&lt;models&gt;/&lt;model GUID&gt;</c>). Null, empty, or missing yields null.</param>
        /// <returns>Full projector path, or null.</returns>
        public static string FindProjectorPath(string modelDirectory)
        {
            if (String.IsNullOrEmpty(modelDirectory) || !Directory.Exists(modelDirectory)) return null;
            try
            {
                return Directory.GetFiles(modelDirectory)
                    .Where(f => IsProjectorFileName(Path.GetFileName(f)))
                    .OrderBy(f => f, StringComparer.Ordinal)
                    .Select(Path.GetFullPath)
                    .FirstOrDefault();
            }
            catch (IOException)
            {
                return null;
            }
            catch (UnauthorizedAccessException)
            {
                return null;
            }
        }

        /// <summary>
        /// Whether a file name denotes a multimodal projector GGUF.
        /// </summary>
        /// <param name="fileName">File name without directory.</param>
        /// <returns>True for names like <c>mmproj-model-f16.gguf</c>.</returns>
        public static bool IsProjectorFileName(string fileName)
        {
            if (String.IsNullOrEmpty(fileName)) return false;
            return fileName.StartsWith(ProjectorFilePrefix, StringComparison.OrdinalIgnoreCase)
                && fileName.EndsWith(".gguf", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Detect capabilities for a model file. Reads GGUF metadata from <paramref name="modelPath"/> (the entry or
        /// first shard) and from the projector found in <paramref name="modelDirectory"/>, if any. Results are cached.
        /// </summary>
        /// <param name="modelPath">Entry GGUF path.</param>
        /// <param name="modelDirectory">Directory to search for a projector; null skips the search.</param>
        /// <param name="completions">Known completion support (for example from the registry); null derives it from metadata.</param>
        /// <param name="embeddings">Known embedding support; null derives it from metadata.</param>
        /// <returns>New capability report; never null.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="modelPath"/> is null or empty.</exception>
        /// <exception cref="FileNotFoundException">Thrown when the model file does not exist.</exception>
        /// <exception cref="InvalidDataException">Thrown when the model file is not a valid GGUF.</exception>
        public static ModelCapabilityInfo Detect(string modelPath, string modelDirectory = null, bool? completions = null, bool? embeddings = null)
        {
            if (String.IsNullOrEmpty(modelPath)) throw new ArgumentNullException(nameof(modelPath));
            if (!File.Exists(modelPath)) throw new FileNotFoundException("Model file not found.", modelPath);

            string projectorPath = FindProjectorPath(modelDirectory);
            string key = CacheKey(modelPath) + "|" + (projectorPath != null ? CacheKey(projectorPath) : "-")
                + "|" + Flag(completions) + Flag(embeddings);

            if (_Cache.TryGetValue(key, out ModelCapabilityInfo cached)) return cached.Clone();

            Dictionary<string, object> metadata = GgufMetadataReader.ReadMetadata(modelPath);
            Dictionary<string, object> projectorMetadata = null;
            if (projectorPath != null)
            {
                try { projectorMetadata = GgufMetadataReader.ReadMetadata(projectorPath); }
                catch (InvalidDataException) { projectorMetadata = new Dictionary<string, object>(); }
                catch (EndOfStreamException) { projectorMetadata = new Dictionary<string, object>(); }
            }

            ModelCapabilityInfo info = FromMetadata(metadata, projectorMetadata, completions, embeddings);
            info.ProjectorPath = projectorPath;

            if (_Cache.Count >= _MaxCacheEntries) _Cache.Clear();
            _Cache[key] = info.Clone();
            return info;
        }

        /// <summary>
        /// Detect capabilities from already-read metadata.
        /// </summary>
        /// <param name="metadata">Model GGUF metadata.</param>
        /// <param name="projectorMetadata">Projector GGUF metadata, or null when the model has no projector. When
        /// supplied, <c>clip.has_vision_encoder</c> and <c>clip.has_audio_encoder</c> select <c>vision</c> and
        /// <c>audio</c>; if neither key exists, <c>vision</c> is assumed.</param>
        /// <param name="completions">Known completion support; null derives it from metadata.</param>
        /// <param name="embeddings">Known embedding support; null derives it from metadata.</param>
        /// <returns>New capability report; never null. <see cref="ModelCapabilityInfo.ProjectorPath"/> is not set.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="metadata"/> is null.</exception>
        public static ModelCapabilityInfo FromMetadata(
            IReadOnlyDictionary<string, object> metadata,
            IReadOnlyDictionary<string, object> projectorMetadata = null,
            bool? completions = null,
            bool? embeddings = null)
        {
            ArgumentNullException.ThrowIfNull(metadata);

            GgufMetadataReader.DetectCapabilities(metadata, out string architecture, out bool detectedEmbeddings, out bool detectedCompletions);
            bool supportsCompletions = completions ?? detectedCompletions;
            bool supportsEmbeddings = embeddings ?? detectedEmbeddings;

            string template = metadata.TryGetValue("tokenizer.chat_template", out object templateValue) ? templateValue as string : null;
            if (String.IsNullOrEmpty(template)) template = null;

            ModelCapabilityInfo info = new ModelCapabilityInfo
            {
                ChatTemplate = template,
                Architecture = architecture,
                ContextLength = !String.IsNullOrEmpty(architecture) ? ReadLong(metadata, architecture + ".context_length") : null,
                ParameterCount = ReadLong(metadata, "general.parameter_count") ?? ReadLong(metadata, "sharpai.tensor_parameter_count")
            };

            List<string> capabilities = Basic(supportsCompletions, supportsEmbeddings);

            if (supportsCompletions)
            {
                if (template != null && (Contains(template, "tools") || Contains(template, "tool_call")))
                    capabilities.Add(Tools);

                if (metadata.ContainsKey("tokenizer.ggml.fim_pre_token_id") || (template != null && Contains(template, "suffix")))
                    capabilities.Add(Insert);
            }

            if (projectorMetadata != null)
            {
                bool? vision = ReadBool(projectorMetadata, "clip.has_vision_encoder");
                bool? audio = ReadBool(projectorMetadata, "clip.has_audio_encoder");
                if (vision == true || (vision == null && audio == null)) capabilities.Add(Vision);
                if (audio == true) capabilities.Add(Audio);
            }

            if (supportsCompletions && template != null
                && (Contains(template, "<think>") || Contains(template, "enable_thinking") || Contains(template, "reasoning")))
                capabilities.Add(Thinking);

            info.Capabilities = capabilities;
            return info;
        }

        #endregion

        #region Private-Methods

        private static bool Contains(string haystack, string needle)
        {
            return haystack.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static string Flag(bool? value)
        {
            return value == null ? "n" : (value.Value ? "1" : "0");
        }

        private static string CacheKey(string path)
        {
            FileInfo file = new FileInfo(path);
            return file.FullName + "|" + file.Length.ToString(CultureInfo.InvariantCulture) + "|"
                + file.LastWriteTimeUtc.Ticks.ToString(CultureInfo.InvariantCulture);
        }

        private static long? ReadLong(IReadOnlyDictionary<string, object> metadata, string key)
        {
            if (!metadata.TryGetValue(key, out object value) || value == null) return null;
            switch (value)
            {
                case byte v: return v;
                case sbyte v: return v;
                case ushort v: return v;
                case short v: return v;
                case uint v: return v;
                case int v: return v;
                case ulong v: return v > Int64.MaxValue ? null : (long)v;
                case long v: return v;
                default: return null;
            }
        }

        private static bool? ReadBool(IReadOnlyDictionary<string, object> metadata, string key)
        {
            if (!metadata.TryGetValue(key, out object value) || value == null) return null;
            if (value is bool b) return b;
            long? number = ReadLong(metadata, key);
            if (number != null) return number.Value != 0;
            return null;
        }

        #endregion
    }
}
