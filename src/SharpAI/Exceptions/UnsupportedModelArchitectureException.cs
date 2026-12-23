namespace SharpAI.Exceptions
{
    using System;

    /// <summary>
    /// Thrown when a model's architecture is not supported by the native inference library (llama.cpp) bundled with
    /// this build. Callers should surface this as a client error: the request names a model this build cannot run.
    /// </summary>
    public class UnsupportedModelArchitectureException : Exception
    {
        private string _Architecture = String.Empty;

        /// <summary>
        /// Instantiate.
        /// </summary>
        public UnsupportedModelArchitectureException()
        {
        }

        /// <summary>
        /// Instantiate with a message.
        /// </summary>
        /// <param name="message">Message describing the condition.</param>
        public UnsupportedModelArchitectureException(string message)
            : base(message)
        {
        }

        /// <summary>
        /// Instantiate with a message and inner exception.
        /// </summary>
        /// <param name="message">Message describing the condition.</param>
        /// <param name="innerException">Inner exception.</param>
        public UnsupportedModelArchitectureException(string message, Exception innerException)
            : base(message, innerException)
        {
        }

        /// <summary>
        /// Instantiate with the architecture, a message, and an inner exception.
        /// </summary>
        /// <param name="architecture">GGUF architecture name (for example <c>qwen4exp</c>); null is treated as empty.</param>
        /// <param name="message">Message describing the condition.</param>
        /// <param name="innerException">Inner exception; may be null.</param>
        public UnsupportedModelArchitectureException(string architecture, string message, Exception innerException)
            : base(message, innerException)
        {
            Architecture = architecture;
        }

        /// <summary>
        /// GGUF architecture name the native library rejected. Never null; empty when unknown.
        /// </summary>
        public string Architecture
        {
            get { return _Architecture; }
            set { _Architecture = value ?? String.Empty; }
        }
    }
}
