namespace SharpAI.Operations
{
    using System;
    using System.Collections.Generic;

    /// <summary>
    /// The sampled token at one generation step, its log probability, and the most likely alternatives.
    /// </summary>
    public class TokenLogprob
    {
        /// <summary>
        /// Sampled token text. Never null.
        /// </summary>
        public string Token
        {
            get { return _Token; }
            set { _Token = value ?? String.Empty; }
        }

        /// <summary>
        /// Vocabulary id of the sampled token.
        /// </summary>
        public int TokenId { get; set; }

        /// <summary>
        /// Natural-log probability of the sampled token under the model's distribution (before temperature).
        /// </summary>
        public float Logprob { get; set; }

        /// <summary>
        /// The most likely tokens at this step, most likely first. Never null; empty when none were requested.
        /// </summary>
        public List<TokenAlternative> TopAlternatives
        {
            get { return _TopAlternatives; }
            set { _TopAlternatives = value ?? new List<TokenAlternative>(); }
        }

        private string _Token = String.Empty;
        private List<TokenAlternative> _TopAlternatives = new List<TokenAlternative>();

        /// <summary>
        /// Create an empty entry.
        /// </summary>
        public TokenLogprob()
        {
        }
    }
}
