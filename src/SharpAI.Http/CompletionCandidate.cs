namespace SharpAI.Http
{
    using System;
    using SharpAI.Operations;

    /// <summary>
    /// One generated text-completion candidate, kept while choosing the best of several (<c>best_of</c>).
    /// </summary>
    internal sealed class CompletionCandidate
    {
        /// <summary>Generated text. Never null.</summary>
        public string Text
        {
            get { return _Text; }
            set { _Text = value ?? String.Empty; }
        }

        /// <summary>Per-token log probabilities, or null when not collected.</summary>
        public TokenLogprobCollector? Logprobs { get; set; }

        /// <summary>Finish reason: stop or length.</summary>
        public string FinishReason { get; set; } = "stop";

        private string _Text = String.Empty;
    }
}
