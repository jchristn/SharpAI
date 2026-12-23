namespace SharpAI.Http.Multipart
{
    using System;

    /// <summary>
    /// Thrown when an upload exceeds the configured size limit; hosts answer HTTP 413.
    /// </summary>
    public sealed class MultipartTooLargeException : Exception
    {
        /// <summary>
        /// The limit that was exceeded, in bytes.
        /// </summary>
        public long LimitBytes
        {
            get { return _LimitBytes; }
        }

        private readonly long _LimitBytes;

        /// <summary>
        /// Create the exception.
        /// </summary>
        /// <param name="limitBytes">The limit in bytes.</param>
        public MultipartTooLargeException(long limitBytes)
            : base("The upload exceeds the maximum size of " + limitBytes + " bytes.")
        {
            _LimitBytes = limitBytes;
        }
    }
}
