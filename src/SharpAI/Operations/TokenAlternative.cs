namespace SharpAI.Operations
{
    using System;

    /// <summary>
    /// One candidate token and its log probability at a sampling step.
    /// </summary>
    public class TokenAlternative
    {
        /// <summary>
        /// Token text. Never null.
        /// </summary>
        public string Token
        {
            get { return _Token; }
            set { _Token = value ?? String.Empty; }
        }

        /// <summary>
        /// Vocabulary id of the token.
        /// </summary>
        public int TokenId { get; set; }

        /// <summary>
        /// Natural-log probability of the token under the model's distribution (before temperature). At most 0.
        /// </summary>
        public float Logprob { get; set; }

        private string _Token = String.Empty;

        /// <summary>
        /// Create an empty alternative.
        /// </summary>
        public TokenAlternative()
        {
        }
    }
}
