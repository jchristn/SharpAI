namespace SharpAI.Classes.Runtime
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Threading;

    /// <summary>
    /// Keeps the most recent error messages written by llama.cpp, whether or not native logging is enabled,
    /// so a failed model load can report the native reason (for example, an unknown model architecture).
    /// </summary>
    /// <remarks>Thread safe. Holds at most <see cref="Capacity"/> messages; older messages are discarded.</remarks>
    public static class NativeErrorLog
    {
        /// <summary>
        /// Maximum number of messages retained. Fixed at 32.
        /// </summary>
        public const int Capacity = 32;

        /// <summary>
        /// Sequence number of the most recently recorded message; 0 before any message. Use it as a marker
        /// with <see cref="Since(long)"/> to read only the messages written after an operation started.
        /// </summary>
        public static long Current
        {
            get { return Interlocked.Read(ref _Sequence); }
        }

        private static readonly object _Lock = new object();
        private static readonly Queue<NativeErrorEntry> _Entries = new Queue<NativeErrorEntry>();
        private static long _Sequence = 0;

        /// <summary>
        /// Records one native error message. Null, empty or whitespace messages are ignored.
        /// </summary>
        /// <param name="message">Message text from llama.cpp; trailing whitespace is removed.</param>
        public static void Record(string message)
        {
            if (String.IsNullOrWhiteSpace(message)) return;
            string trimmed = message.Trim();
            lock (_Lock)
            {
                long sequence = Interlocked.Increment(ref _Sequence);
                _Entries.Enqueue(new NativeErrorEntry(sequence, trimmed));
                while (_Entries.Count > Capacity) _Entries.Dequeue();
            }
        }

        /// <summary>
        /// Returns the messages recorded after the given marker, oldest first. Messages from concurrent native
        /// operations may be included. Never null.
        /// </summary>
        /// <param name="marker">A value previously read from <see cref="Current"/>.</param>
        /// <returns>Messages newer than the marker.</returns>
        public static List<string> Since(long marker)
        {
            lock (_Lock)
            {
                return _Entries.Where(entry => entry.Sequence > marker).Select(entry => entry.Message).ToList();
            }
        }
    }
}
