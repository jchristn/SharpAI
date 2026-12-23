namespace SharpAI.Http
{
    using System;
    using System.Collections.Generic;
    using System.Threading;
    using System.Threading.Tasks;
    using SharpAI.Engines;
    using SharpAI.Helpers;
    using SharpAI.Models;
    using SharpAI.Models.Ollama;
    using SharpAI.Operations;
    using SharpAI.Prompts;
    using SharpAI.Tools;

    /// <summary>
    /// The shared chat pipeline behind Chat Completions, the Responses API, and audio transcription: render the prompt
    /// (tool instruction, chat template, reasoning mode), check it fits the context, then generate while separating
    /// reasoning, answer text, and tool calls. Stateless and thread-safe; per-request state lives in the arguments.
    /// </summary>
    public static class ChatGeneration
    {
        #region Public-Methods

        /// <summary>
        /// Render and validate a chat prompt.
        /// </summary>
        /// <param name="models">Host model policy; must not be null.</param>
        /// <param name="engine">Loaded engine; must not be null.</param>
        /// <param name="model">Model being run; must not be null.</param>
        /// <param name="requestedModel">Model name as requested, for error messages.</param>
        /// <param name="options">What to generate; must not be null. A tool instruction may be added to its messages.</param>
        /// <returns>The plan.</returns>
        /// <exception cref="ArgumentNullException">Thrown when an argument is null.</exception>
        /// <exception cref="NotSupportedException">Thrown when the model cannot read the attached media.</exception>
        /// <exception cref="SharpAI.Exceptions.ContextLimitException">Thrown when the prompt plus output budget exceeds the context.</exception>
        public static ChatGenerationPlan Prepare(IInferenceModels models, LlamaSharpEngine engine, ModelFile model, string requestedModel, ChatGenerationOptions options)
        {
            ChatGenerationPlan plan = Render(models, engine, model, options);
            MediaSupport.Validate(engine, plan.Media, requestedModel ?? model.Name);
            if (options.FitMaxTokensToContext && plan.Media.Count == 0 && plan.MaxTokens > 0)
            {
                int available = engine.GetContextSize() - engine.CountTokens(plan.Prompt, true, true);
                if (available >= 1 && available < plan.MaxTokens) plan.MaxTokens = available;
            }
            engine.ValidateContext(plan.Prompt, plan.Media, plan.MaxTokens);
            return plan;
        }

        /// <summary>
        /// Render a chat prompt (tool instruction, chat template, reasoning mode) without checking media support or
        /// context size, for example to count prompt tokens.
        /// </summary>
        /// <param name="models">Host model policy; must not be null.</param>
        /// <param name="engine">Loaded engine; must not be null.</param>
        /// <param name="model">Model being run; must not be null.</param>
        /// <param name="options">What to generate; must not be null. A tool instruction may be added to its messages.</param>
        /// <returns>The plan.</returns>
        /// <exception cref="ArgumentNullException">Thrown when an argument is null.</exception>
        public static ChatGenerationPlan Render(IInferenceModels models, LlamaSharpEngine engine, ModelFile model, ChatGenerationOptions options)
        {
            ArgumentNullException.ThrowIfNull(models);
            ArgumentNullException.ThrowIfNull(engine);
            ArgumentNullException.ThrowIfNull(model);
            ArgumentNullException.ThrowIfNull(options);

            List<MediaInput> media = ChatMessageBuilder.CollectMedia(options.Messages);
            bool toolsEnabled = options.Tools.Count > 0 && options.ToolsAllowed;
            if (toolsEnabled) InjectToolInstruction(options.Messages, options.Tools, options.ToolsRequired, options.RequiredToolName);

            ChatTemplateResult template = models.FormatChat(engine, model, options.Messages);
            string prompt = PrepareReasoningPrompt(template.Prompt, options.ReasoningMode, engine.UsesThinkingTags);
            return new ChatGenerationPlan
            {
                Prompt = prompt,
                Media = media,
                StartInsideReasoning = ReasoningSplitter.PromptOpensReasoning(prompt),
                ToolsEnabled = toolsEnabled,
                SingleToolCall = options.SingleToolCall,
                ReasoningMode = options.ReasoningMode,
                MaxTokens = options.MaxTokens,
                Temperature = options.Temperature,
                Stop = options.Stop,
                Grammar = toolsEnabled ? null : options.Grammar
            };
        }

        /// <summary>
        /// Generate one answer for a plan.
        /// </summary>
        /// <param name="engine">Loaded engine; must not be null.</param>
        /// <param name="plan">Prepared plan; must not be null.</param>
        /// <param name="statistics">Request statistics accumulator; must not be null.</param>
        /// <param name="sampling">Request sampling controls, or null.</param>
        /// <param name="onDelta">Called with each non-empty delta as it is released, and with the final delta
        /// (<see cref="ChatDelta.IsFinal"/>) when it is not empty; null to collect only.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>The result.</returns>
        /// <exception cref="ArgumentNullException">Thrown when a required argument is null.</exception>
        public static async Task<ChatGenerationResult> RunAsync(LlamaSharpEngine engine, ChatGenerationPlan plan, InferenceStatistics statistics,
            OllamaCompletionOptions? sampling, Func<ChatDelta, CancellationToken, Task>? onDelta, CancellationToken token)
        {
            ArgumentNullException.ThrowIfNull(engine);
            ArgumentNullException.ThrowIfNull(plan);
            ArgumentNullException.ThrowIfNull(statistics);

            ChatStreamProcessor processor = new ChatStreamProcessor(plan.ReasoningMode, plan.StartInsideReasoning, plan.ToolsEnabled, plan.SingleToolCall);
            int before = statistics.CompletionTokens;
            await foreach (string text in engine.GenerateChatCompletionStreamAsync(plan.Prompt, plan.Media, plan.MaxTokens, plan.Temperature,
                plan.Stop, plan.Grammar, token, statistics, sampling).ConfigureAwait(false))
            {
                ChatDelta delta = processor.Process(text);
                if (onDelta != null && !delta.IsEmpty) await onDelta(delta, token).ConfigureAwait(false);
            }

            ChatDelta final = processor.Finish();
            if (onDelta != null && !final.IsEmpty) await onDelta(final, token).ConfigureAwait(false);

            int generated = statistics.CompletionTokens - before;
            return new ChatGenerationResult
            {
                Content = processor.Content,
                Reasoning = processor.Reasoning,
                ToolCalls = processor.ToolCalls,
                CompletionTokens = generated,
                ReachedTokenLimit = generated >= plan.MaxTokens,
                ReasoningTokens = processor.Reasoning.Length > 0 ? engine.CountTokens(processor.Reasoning, false, true) : 0
            };
        }

        /// <summary>
        /// Build request sampling controls.
        /// </summary>
        /// <param name="topP">Nucleus sampling, or null.</param>
        /// <param name="presencePenalty">Presence penalty, or null.</param>
        /// <param name="frequencyPenalty">Frequency penalty, or null.</param>
        /// <param name="seed">Seed, or null.</param>
        /// <param name="collector">Logprob collector, or null.</param>
        /// <param name="logitBias">Token bias, or null.</param>
        /// <returns>Sampling options.</returns>
        public static OllamaCompletionOptions BuildSampling(float? topP, float? presencePenalty, float? frequencyPenalty, int? seed,
            TokenLogprobCollector? collector, Dictionary<int, float>? logitBias)
        {
            return new OllamaCompletionOptions
            {
                TopP = topP,
                PresencePenalty = presencePenalty,
                FrequencyPenalty = frequencyPenalty,
                Seed = seed,
                LogprobCollector = collector,
                LogitBias = logitBias
            };
        }

        /// <summary>
        /// Prepare a rendered prompt for a reasoning mode: when reasoning is suppressed, close an opened
        /// <c>&lt;think&gt;</c> block, or pre-fill an empty one when the template uses think tags, so the model answers
        /// without reasoning. See <see cref="ReasoningSplitter.SuppressReasoning"/>.
        /// </summary>
        /// <param name="prompt">Rendered prompt.</param>
        /// <param name="mode">Reasoning mode.</param>
        /// <param name="templateUsesThinkingTags">True when the model's chat template uses <c>&lt;think&gt;</c> tags.</param>
        /// <returns>The prompt to generate from.</returns>
        public static string PrepareReasoningPrompt(string prompt, ReasoningModeEnum mode, bool templateUsesThinkingTags)
        {
            if (mode == ReasoningModeEnum.Suppress) return ReasoningSplitter.SuppressReasoning(prompt, templateUsesThinkingTags);
            return prompt;
        }

        /// <summary>
        /// Seed for one of several choices: the request seed plus the choice index, so choices differ but stay reproducible.
        /// </summary>
        /// <param name="seed">Request seed; null for random sampling.</param>
        /// <param name="choice">Zero-based choice index.</param>
        /// <returns>The choice's seed, or null when no seed was requested.</returns>
        public static int? ChoiceSeed(int? seed, int choice)
        {
            if (!seed.HasValue) return null;
            return unchecked(seed.Value + choice);
        }

        /// <summary>
        /// Add the tool-description instruction to the first system message, or insert a system message at the front.
        /// </summary>
        /// <param name="messages">Messages; must not be null.</param>
        /// <param name="tools">Tools on offer.</param>
        /// <param name="required">True when a tool call is required.</param>
        /// <param name="requiredName">The function that must be called, or null.</param>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="messages"/> is null.</exception>
        public static void InjectToolInstruction(List<ChatMessage> messages, List<ToolDefinition> tools, bool required, string? requiredName)
        {
            ArgumentNullException.ThrowIfNull(messages);
            string instruction = ToolPromptBuilder.BuildSystemInstruction(tools, required, requiredName);
            if (String.IsNullOrEmpty(instruction)) return;

            for (int i = 0; i < messages.Count; i++)
            {
                if (String.Equals(messages[i].Role, "system", StringComparison.OrdinalIgnoreCase))
                {
                    messages[i].Content = (messages[i].Content ?? String.Empty).TrimEnd() + "\n\n" + instruction;
                    return;
                }
            }

            messages.Insert(0, new ChatMessage { Role = "system", Content = instruction, Timestamp = DateTime.UtcNow });
        }

        /// <summary>
        /// Apply a preset's default system prompt: prepend it only when the conversation has no system message.
        /// </summary>
        /// <param name="messages">Messages; must not be null.</param>
        /// <param name="systemPrompt">Preset system prompt; null or empty does nothing.</param>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="messages"/> is null.</exception>
        public static void ApplyPresetSystemPrompt(List<ChatMessage> messages, string? systemPrompt)
        {
            ArgumentNullException.ThrowIfNull(messages);
            if (String.IsNullOrEmpty(systemPrompt)) return;
            for (int i = 0; i < messages.Count; i++)
            {
                if (String.Equals(messages[i].Role, "system", StringComparison.OrdinalIgnoreCase)) return;
            }
            messages.Insert(0, new ChatMessage { Role = "system", Content = systemPrompt, Timestamp = DateTime.UtcNow });
        }

        /// <summary>
        /// Merge request stop sequences with a preset's, removing duplicates.
        /// </summary>
        /// <param name="requestStop">Request stop sequences, or null.</param>
        /// <param name="presetStop">Preset stop sequences, or null.</param>
        /// <returns>The merged sequences, or null when empty.</returns>
        public static string[]? MergeStop(string[]? requestStop, List<string>? presetStop)
        {
            List<string> merged = new List<string>();
            if (requestStop != null) merged.AddRange(requestStop);
            if (presetStop != null)
            {
                foreach (string s in presetStop)
                {
                    if (!String.IsNullOrEmpty(s) && !merged.Contains(s)) merged.Add(s);
                }
            }
            return merged.Count > 0 ? merged.ToArray() : null;
        }

        #endregion
    }
}
