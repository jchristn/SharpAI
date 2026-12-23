namespace SharpAI.Helpers
{
    using System;
    using System.Globalization;
    using System.Text.RegularExpressions;
    using System.Threading;

    /// <summary>
    /// Parses Ollama <c>keep_alive</c> values. A value is either a number of seconds (JSON number or a plain
    /// numeric string such as <c>"300"</c>, <c>"0"</c>, <c>"-1"</c>) or a Go-style duration string such as
    /// <c>"5m"</c>, <c>"1h30m"</c>, <c>"300ms"</c>, <c>"10s"</c> (units <c>ns</c>, <c>us</c>, <c>µs</c>, <c>ms</c>,
    /// <c>s</c>, <c>m</c>, <c>h</c>). Zero means unload as soon as the request finishes; any negative value means
    /// keep the model loaded indefinitely and is normalized to <see cref="Timeout.InfiniteTimeSpan"/>.
    /// Thread-safe; all members are stateless.
    /// </summary>
    public static class KeepAliveParser
    {
        #region Private-Members

        private static readonly Regex _DurationPattern = new Regex(
            @"^[+-]?((\d+(\.\d*)?|\.\d+)(ns|us|µs|μs|ms|s|m|h))+$",
            RegexOptions.CultureInvariant);

        private static readonly Regex _SegmentPattern = new Regex(
            @"(\d+(\.\d*)?|\.\d+)(ns|us|µs|μs|ms|s|m|h)",
            RegexOptions.CultureInvariant);

        #endregion

        #region Public-Methods

        /// <summary>
        /// Parse a keep-alive value.
        /// </summary>
        /// <param name="value">Keep-alive string; null, empty, or whitespace means no value was supplied.</param>
        /// <returns>
        /// Null when no value was supplied; <see cref="TimeSpan.Zero"/> to unload after the request;
        /// <see cref="Timeout.InfiniteTimeSpan"/> (negative) to never evict; otherwise the idle duration.
        /// </returns>
        /// <exception cref="FormatException">Thrown when the value is neither a number nor a valid duration.</exception>
        public static TimeSpan? Parse(string value)
        {
            if (!TryParse(value, out TimeSpan? result))
                throw new FormatException("Invalid keep_alive value '" + value + "'. Use a number of seconds or a duration such as \"5m\", \"1h30m\", \"300ms\", \"0\", or \"-1\".");
            return result;
        }

        /// <summary>
        /// Try to parse a keep-alive value.
        /// </summary>
        /// <param name="value">Keep-alive string; null, empty, or whitespace means no value was supplied.</param>
        /// <param name="result">Parsed value (see <see cref="Parse"/>); null when no value was supplied or parsing failed.</param>
        /// <returns>True when the value is absent or valid; false when it is malformed.</returns>
        public static bool TryParse(string value, out TimeSpan? result)
        {
            result = null;
            if (String.IsNullOrWhiteSpace(value)) return true;

            string trimmed = value.Trim();

            if (Double.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out double seconds))
            {
                if (Double.IsNaN(seconds) || Double.IsInfinity(seconds)) return false;
                result = FromSeconds(seconds);
                return true;
            }

            if (!_DurationPattern.IsMatch(trimmed)) return false;

            bool negative = trimmed.StartsWith("-", StringComparison.Ordinal);
            double totalSeconds = 0;
            foreach (Match segment in _SegmentPattern.Matches(trimmed))
            {
                if (!Double.TryParse(segment.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double amount)) return false;
                totalSeconds += amount * UnitSeconds(segment.Groups[3].Value);
            }

            result = FromSeconds(negative ? -totalSeconds : totalSeconds);
            return true;
        }

        /// <summary>
        /// Format a keep-alive duration as the numeric-seconds string accepted by Ollama and SharpAI.
        /// </summary>
        /// <param name="value">Duration; null yields null, negative yields <c>"-1"</c>.</param>
        /// <returns>Seconds as an invariant-culture string, or null.</returns>
        public static string Format(TimeSpan? value)
        {
            if (value == null) return null;
            if (value.Value < TimeSpan.Zero) return "-1";
            return value.Value.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture);
        }

        #endregion

        #region Private-Methods

        private static TimeSpan FromSeconds(double seconds)
        {
            if (seconds < 0) return Timeout.InfiniteTimeSpan;
            if (seconds >= TimeSpan.MaxValue.TotalSeconds) return TimeSpan.MaxValue;
            return TimeSpan.FromTicks((long)Math.Round(seconds * TimeSpan.TicksPerSecond));
        }

        private static double UnitSeconds(string unit)
        {
            switch (unit)
            {
                case "ns": return 1e-9;
                case "us":
                case "µs":
                case "μs": return 1e-6;
                case "ms": return 1e-3;
                case "s": return 1;
                case "m": return 60;
                case "h": return 3600;
                default: throw new FormatException("Unknown duration unit '" + unit + "'.");
            }
        }

        #endregion
    }
}
