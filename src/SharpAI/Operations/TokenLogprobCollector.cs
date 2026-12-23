namespace SharpAI.Operations
{
    using System;
    using System.Collections.Generic;

    /// <summary>
    /// Collects per-token log probabilities during one generation. Attach it to the request's sampling options
    /// (<see cref="SharpAI.Models.Ollama.OllamaCompletionOptions.LogprobCollector"/>); the sampler appends one entry per
    /// generated token. One instance per generation; not thread-safe.
    /// </summary>
    public class TokenLogprobCollector
    {
        /// <summary>
        /// Number of alternatives to record per step. Default 0, minimum 0, maximum 20.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the value is outside 0 to 20.</exception>
        public int TopCount
        {
            get { return _TopCount; }
            set
            {
                if (value < 0 || value > 20) throw new ArgumentOutOfRangeException(nameof(TopCount), "TopCount must be between 0 and 20.");
                _TopCount = value;
            }
        }

        /// <summary>
        /// Recorded entries in generation order. Never null.
        /// </summary>
        public List<TokenLogprob> Entries
        {
            get { return _Entries; }
        }

        /// <summary>
        /// Sum of the sampled tokens' log probabilities.
        /// </summary>
        public double TotalLogprob
        {
            get
            {
                double total = 0;
                foreach (TokenLogprob entry in _Entries) total += entry.Logprob;
                return total;
            }
        }

        private int _TopCount = 0;
        private readonly List<TokenLogprob> _Entries = new List<TokenLogprob>();

        /// <summary>
        /// Create a collector.
        /// </summary>
        /// <param name="topCount">Alternatives to record per step, 0 to 20.</param>
        public TokenLogprobCollector(int topCount = 0)
        {
            TopCount = topCount;
        }

        /// <summary>
        /// Add an entry.
        /// </summary>
        /// <param name="entry">Entry; must not be null.</param>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="entry"/> is null.</exception>
        public void Add(TokenLogprob entry)
        {
            ArgumentNullException.ThrowIfNull(entry);
            _Entries.Add(entry);
        }
    }
}
