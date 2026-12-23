namespace SharpAI.Http
{
    using System;
    using System.IO;
    using System.Text;
    using SharpAI.Prompts;

    /// <summary>
    /// Decides whether a file is used as an image, audio, inline text, or not at all, from its bytes, declared media
    /// type, and file name, and converts it to model input. Stateless and thread-safe.
    /// </summary>
    public static class InputFileClassifier
    {
        private static readonly string[] _TextExtensions = new string[]
        {
            ".txt", ".md", ".markdown", ".csv", ".tsv", ".json", ".jsonl", ".ndjson", ".xml", ".yaml", ".yml", ".html", ".htm",
            ".log", ".ini", ".toml", ".cs", ".py", ".js", ".ts", ".java", ".c", ".h", ".cpp", ".go", ".rs", ".rb", ".sh", ".sql", ".css"
        };

        /// <summary>
        /// Classify a file.
        /// </summary>
        /// <param name="file">File; must not be null.</param>
        /// <returns>The kind.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="file"/> is null.</exception>
        public static InputFileKindEnum Classify(InputFileContent file)
        {
            ArgumentNullException.ThrowIfNull(file);
            string? sniffed = MediaInput.SniffMediaType(file.Data);
            if (sniffed != null) return sniffed.StartsWith("audio/", StringComparison.Ordinal) ? InputFileKindEnum.Audio : InputFileKindEnum.Image;

            string mediaType = file.MediaType.ToLowerInvariant();
            int semicolon = mediaType.IndexOf(';');
            if (semicolon >= 0) mediaType = mediaType.Substring(0, semicolon).Trim();
            bool textType = mediaType.StartsWith("text/", StringComparison.Ordinal)
                || mediaType == "application/json" || mediaType == "application/xml" || mediaType == "application/x-ndjson"
                || mediaType == "application/yaml" || mediaType == "application/x-yaml" || mediaType == "application/csv"
                || mediaType.EndsWith("+json", StringComparison.Ordinal) || mediaType.EndsWith("+xml", StringComparison.Ordinal);
            string extension = Path.GetExtension(file.Filename ?? String.Empty).ToLowerInvariant();
            bool textExtension = Array.IndexOf(_TextExtensions, extension) >= 0;
            bool genericType = mediaType == "application/octet-stream" || mediaType.Length == 0;
            if ((textType || (genericType && textExtension)) && IsUtf8Text(file.Data)) return InputFileKindEnum.Text;
            return InputFileKindEnum.Unsupported;
        }

        /// <summary>
        /// Convert an image or audio file to media input.
        /// </summary>
        /// <param name="file">File; must not be null.</param>
        /// <returns>Media input.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="file"/> is null.</exception>
        /// <exception cref="FormatException">Thrown when the bytes are not a recognized image or audio format.</exception>
        public static MediaInput ToMedia(InputFileContent file)
        {
            ArgumentNullException.ThrowIfNull(file);
            return MediaInput.FromBytes(file.Data, file.MediaType);
        }

        /// <summary>
        /// Render a text file for the prompt, labelled with its name.
        /// </summary>
        /// <param name="file">File; must not be null.</param>
        /// <returns>Prompt text.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="file"/> is null.</exception>
        public static string ToPromptText(InputFileContent file)
        {
            ArgumentNullException.ThrowIfNull(file);
            string text = Encoding.UTF8.GetString(file.Data);
            if (text.Length > 0 && text[0] == '\uFEFF') text = text.Substring(1);
            string label = String.IsNullOrWhiteSpace(file.Filename) ? "file" : "file '" + file.Filename + "'";
            return "Contents of " + label + ":\n" + text.TrimEnd();
        }

        private static bool IsUtf8Text(byte[] data)
        {
            if (data == null) return false;
            if (Array.IndexOf(data, (byte)0) >= 0) return false;
            try
            {
                UTF8Encoding strict = new UTF8Encoding(false, true);
                strict.GetString(data);
                return true;
            }
            catch (DecoderFallbackException)
            {
                return false;
            }
        }
    }
}
