namespace SharpAI.Classes.Runtime
{
    /// <summary>
    /// One native error message retained by <see cref="NativeErrorLog"/>. Immutable and thread safe.
    /// </summary>
    internal sealed class NativeErrorEntry
    {
        /// <summary>
        /// Order in which the message was recorded; starts at 1.
        /// </summary>
        public long Sequence { get; }

        /// <summary>
        /// Trimmed message text. Never null.
        /// </summary>
        public string Message { get; }

        /// <summary>
        /// Creates an entry.
        /// </summary>
        /// <param name="sequence">Order in which the message was recorded.</param>
        /// <param name="message">Trimmed message text; null is stored as empty.</param>
        public NativeErrorEntry(long sequence, string message)
        {
            Sequence = sequence;
            Message = message ?? string.Empty;
        }
    }
}
