namespace SharpAI.Http.Audio
{
    using System;
    using System.Globalization;
    using System.Text;
    using System.Text.Json.Nodes;

    /// <summary>
    /// Renders a transcript in the OpenAI <c>response_format</c> shapes: verbose JSON with one segment, SubRip (SRT),
    /// and WebVTT, each as a single cue spanning the audio. Stateless and thread-safe.
    /// </summary>
    public static class TranscriptFormatter
    {
        private static readonly System.Collections.Generic.Dictionary<string, string> _Languages = new System.Collections.Generic.Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["en"] = "english", ["es"] = "spanish", ["fr"] = "french", ["de"] = "german", ["it"] = "italian", ["pt"] = "portuguese",
            ["nl"] = "dutch", ["ru"] = "russian", ["ja"] = "japanese", ["zh"] = "chinese", ["ko"] = "korean", ["ar"] = "arabic",
            ["hi"] = "hindi", ["pl"] = "polish", ["tr"] = "turkish", ["sv"] = "swedish", ["uk"] = "ukrainian"
        };

        /// <summary>
        /// Format a time as <c>HH:MM:SS,mmm</c> (SRT) or <c>HH:MM:SS.mmm</c> (VTT).
        /// </summary>
        /// <param name="seconds">Seconds; negative values are treated as 0.</param>
        /// <param name="separator">Separator before milliseconds: ',' for SRT, '.' for VTT.</param>
        /// <returns>The time stamp.</returns>
        public static string Timestamp(double seconds, char separator)
        {
            long milliseconds = (long)Math.Round(Math.Max(0, seconds) * 1000.0, MidpointRounding.AwayFromZero);
            long hours = milliseconds / 3600000;
            long minutes = milliseconds / 60000 % 60;
            long secs = milliseconds / 1000 % 60;
            long millis = milliseconds % 1000;
            return hours.ToString("00", CultureInfo.InvariantCulture) + ":" + minutes.ToString("00", CultureInfo.InvariantCulture) + ":"
                + secs.ToString("00", CultureInfo.InvariantCulture) + separator + millis.ToString("000", CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// SubRip text with one cue.
        /// </summary>
        /// <param name="text">Transcript; null is treated as empty.</param>
        /// <param name="duration">Cue end, seconds.</param>
        /// <returns>SRT text.</returns>
        public static string Srt(string? text, double duration)
        {
            StringBuilder builder = new StringBuilder();
            builder.Append("1\n").Append(Timestamp(0, ',')).Append(" --> ").Append(Timestamp(duration, ',')).Append('\n');
            builder.Append((text ?? String.Empty).Trim()).Append("\n\n");
            return builder.ToString();
        }

        /// <summary>
        /// WebVTT text with one cue.
        /// </summary>
        /// <param name="text">Transcript; null is treated as empty.</param>
        /// <param name="duration">Cue end, seconds.</param>
        /// <returns>VTT text.</returns>
        public static string Vtt(string? text, double duration)
        {
            StringBuilder builder = new StringBuilder();
            builder.Append("WEBVTT\n\n");
            builder.Append(Timestamp(0, '.')).Append(" --> ").Append(Timestamp(duration, '.')).Append('\n');
            builder.Append((text ?? String.Empty).Trim()).Append("\n\n");
            return builder.ToString();
        }

        /// <summary>
        /// Verbose JSON: <c>{task, language, duration, text, segments:[one segment spanning the audio], usage}</c>.
        /// </summary>
        /// <param name="task"><c>transcribe</c> or <c>translate</c>.</param>
        /// <param name="language">Language name, for example <c>english</c>.</param>
        /// <param name="duration">Duration, seconds.</param>
        /// <param name="text">Transcript; null is treated as empty.</param>
        /// <param name="temperature">Sampling temperature used.</param>
        /// <param name="usage">Usage object, or null.</param>
        /// <returns>The object.</returns>
        public static JsonObject VerboseJson(string task, string language, double duration, string? text, float temperature, JsonObject? usage)
        {
            string transcript = (text ?? String.Empty).Trim();
            double rounded = Math.Round(duration, 3);
            JsonObject result = new JsonObject
            {
                ["task"] = task,
                ["language"] = language,
                ["duration"] = rounded,
                ["text"] = transcript,
                ["segments"] = new JsonArray
                {
                    new JsonObject
                    {
                        ["id"] = 0,
                        ["seek"] = 0,
                        ["start"] = 0.0,
                        ["end"] = rounded,
                        ["text"] = transcript.Length > 0 ? " " + transcript : String.Empty,
                        ["tokens"] = new JsonArray(),
                        ["temperature"] = temperature,
                        ["avg_logprob"] = 0.0,
                        ["compression_ratio"] = 0.0,
                        ["no_speech_prob"] = 0.0
                    }
                }
            };
            if (usage != null) result["usage"] = usage;
            return result;
        }

        /// <summary>
        /// Estimated speaking time for a transcript when the audio duration is unknown (2.5 words per second, at least 1 second).
        /// </summary>
        /// <param name="text">Transcript; null is treated as empty.</param>
        /// <returns>Seconds.</returns>
        public static double EstimateDuration(string? text)
        {
            int words = (text ?? String.Empty).Split(new char[] { ' ', '\n', '\t' }, StringSplitOptions.RemoveEmptyEntries).Length;
            return Math.Max(1.0, words / 2.5);
        }

        /// <summary>
        /// English language name for an ISO 639-1 code (for example <c>en</c> becomes <c>english</c>); other values are
        /// returned lowercased.
        /// </summary>
        /// <param name="language">Code or name; null returns null.</param>
        /// <returns>The name, or null.</returns>
        public static string? LanguageName(string? language)
        {
            if (String.IsNullOrWhiteSpace(language)) return null;
            string value = language.Trim();
            if (_Languages.TryGetValue(value, out string? known)) return known;
            if (value.Length == 2 || value.Length == 3)
            {
                try
                {
                    CultureInfo culture = CultureInfo.GetCultureInfo(value);
                    if (!String.IsNullOrEmpty(culture.EnglishName) && !culture.EnglishName.StartsWith("Unknown", StringComparison.OrdinalIgnoreCase))
                    {
                        string name = culture.EnglishName;
                        int paren = name.IndexOf(" (", StringComparison.Ordinal);
                        if (paren > 0) name = name.Substring(0, paren);
                        return name.ToLowerInvariant();
                    }
                }
                catch (CultureNotFoundException)
                {
                }
            }
            return value.ToLowerInvariant();
        }
    }
}
