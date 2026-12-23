namespace SharpAI.Operations
{
    using System;
    using System.Collections.Generic;
    using LLama.Native;
    using LLama.Sampling;

    internal sealed class MeasuredSamplingPipeline : DefaultSamplingPipeline
    {
        private readonly Action<SafeLLamaContextHandle, LLamaToken> _Sampled;
        private readonly TokenLogprobCollector _Logprobs;
        internal MeasuredSamplingPipeline(Action<SafeLLamaContextHandle, LLamaToken> sampled, SharpAI.Models.Ollama.OllamaCompletionOptions sampling = null)
        {
            _Sampled = sampled;
            if (sampling != null)
            {
                TopP = sampling.TopP ?? TopP;
                TopK = sampling.TopK ?? TopK;
                MinP = sampling.MinP ?? MinP;
                RepeatPenalty = sampling.RepeatPenalty ?? RepeatPenalty;
                PenaltyCount = sampling.RepeatLastN ?? PenaltyCount;
                PresencePenalty = sampling.PresencePenalty ?? PresencePenalty;
                FrequencyPenalty = sampling.FrequencyPenalty ?? FrequencyPenalty;
                if (sampling.Seed.HasValue) Seed = unchecked((uint)sampling.Seed.Value);
                _Logprobs = sampling.LogprobCollector;
                if (sampling.LogitBias != null && sampling.LogitBias.Count > 0)
                {
                    Dictionary<LLamaToken, float> bias = new Dictionary<LLamaToken, float>();
                    foreach (KeyValuePair<int, float> entry in sampling.LogitBias) bias[(LLamaToken)entry.Key] = entry.Value;
                    LogitBias = bias;
                }
            }
        }
        public override LLamaToken Sample(SafeLLamaContextHandle context, int index)
        {
            float[] logits = null;
            if (_Logprobs != null) logits = context.GetLogitsIth(index).ToArray();
            LLamaToken token = base.Sample(context, index);
            if (logits != null && !token.IsEndOfGeneration(context.ModelHandle.Vocab)) RecordLogprob(context, logits, token);
            _Sampled(context, token);
            return token;
        }

        private void RecordLogprob(SafeLLamaContextHandle context, float[] logits, LLamaToken token)
        {
            float max = Single.NegativeInfinity;
            for (int i = 0; i < logits.Length; i++) if (logits[i] > max) max = logits[i];
            double sum = 0;
            for (int i = 0; i < logits.Length; i++) sum += Math.Exp(logits[i] - max);
            float logSum = (float)Math.Log(sum) + max;

            int sampled = (int)token;
            TokenLogprob entry = new TokenLogprob
            {
                TokenId = sampled,
                Token = TokenText(context, sampled),
                Logprob = sampled >= 0 && sampled < logits.Length ? logits[sampled] - logSum : Single.NegativeInfinity
            };

            int top = Math.Min(_Logprobs.TopCount, logits.Length);
            if (top > 0)
            {
                int[] best = new int[top];
                int filled = 0;
                for (int i = 0; i < logits.Length; i++)
                {
                    if (filled < top)
                    {
                        int position = filled++;
                        while (position > 0 && logits[best[position - 1]] < logits[i]) { best[position] = best[position - 1]; position--; }
                        best[position] = i;
                    }
                    else if (logits[i] > logits[best[top - 1]])
                    {
                        int position = top - 1;
                        while (position > 0 && logits[best[position - 1]] < logits[i]) { best[position] = best[position - 1]; position--; }
                        best[position] = i;
                    }
                }
                for (int i = 0; i < top; i++)
                    entry.TopAlternatives.Add(new TokenAlternative { TokenId = best[i], Token = TokenText(context, best[i]), Logprob = logits[best[i]] - logSum });
            }

            _Logprobs.Add(entry);
        }

        private static string TokenText(SafeLLamaContextHandle context, int id)
        {
            try { return context.ModelHandle.Vocab.LLamaTokenToString((LLamaToken)id, false) ?? String.Empty; }
            catch (Exception) { return String.Empty; }
        }
    }
}
