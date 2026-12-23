namespace SharpAI.Http.Responses
{
    using System;
    using System.Security.Cryptography;

    /// <summary>
    /// Creates OpenAI-style object ids such as <c>resp_…</c>, <c>msg_…</c>, <c>rs_…</c>, <c>fc_…</c>, and <c>call_…</c>.
    /// Ids are random, lowercase hexadecimal after the prefix. Thread-safe.
    /// </summary>
    public static class ResponsesIds
    {
        /// <summary>
        /// Create an id.
        /// </summary>
        /// <param name="prefix">Prefix without the underscore, for example <c>resp</c>; must not be empty.</param>
        /// <param name="bytes">Random bytes; 8 to 64, default 24 (48 hex characters).</param>
        /// <returns>The id.</returns>
        /// <exception cref="ArgumentException">Thrown when <paramref name="prefix"/> is empty.</exception>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="bytes"/> is outside 8 to 64.</exception>
        public static string New(string prefix, int bytes = 24)
        {
            if (String.IsNullOrEmpty(prefix)) throw new ArgumentException("A prefix is required.", nameof(prefix));
            if (bytes < 8 || bytes > 64) throw new ArgumentOutOfRangeException(nameof(bytes));
            return prefix + "_" + Convert.ToHexString(RandomNumberGenerator.GetBytes(bytes)).ToLowerInvariant();
        }
    }
}
