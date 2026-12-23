namespace SharpAI.Helpers
{
    using System;
    using System.Text;

    /// <summary>
    /// Splits streamed model output into visible content and reasoning, where reasoning is wrapped in
    /// <c>&lt;think&gt;</c> ... <c>&lt;/think&gt;</c> (Qwen3, DeepSeek-R1 and similar). Text that could be the start of a
    /// tag is held back until the next token shows whether it is one. Use one instance per generation; not thread-safe.
    /// </summary>
    public class ReasoningSplitter
    {
        /// <summary>
        /// True while the splitter is inside a reasoning block.
        /// </summary>
        public bool InsideReasoning
        {
            get { return _Inside; }
        }

        private readonly string _Open;
        private readonly string _Close;
        private readonly StringBuilder _Buffer = new StringBuilder();
        private bool _Inside;
        private bool _TrimNextContent;
        private bool _TrimNextReasoning;

        /// <summary>
        /// Create a splitter for <c>&lt;think&gt;</c> tags.
        /// </summary>
        /// <param name="startInside">True when the prompt already opened a reasoning block (the chat template ended the
        /// generation prompt with <c>&lt;think&gt;</c>), so output is reasoning until <c>&lt;/think&gt;</c>.</param>
        public ReasoningSplitter(bool startInside = false) : this("<think>", "</think>", startInside)
        {
        }

        /// <summary>
        /// Create a splitter for custom tags.
        /// </summary>
        /// <param name="openTag">Opening tag; must not be empty.</param>
        /// <param name="closeTag">Closing tag; must not be empty.</param>
        /// <param name="startInside">True to start inside a reasoning block.</param>
        /// <exception cref="ArgumentNullException">Thrown when a tag is null or empty.</exception>
        public ReasoningSplitter(string openTag, string closeTag, bool startInside)
        {
            if (String.IsNullOrEmpty(openTag)) throw new ArgumentNullException(nameof(openTag));
            if (String.IsNullOrEmpty(closeTag)) throw new ArgumentNullException(nameof(closeTag));
            _Open = openTag;
            _Close = closeTag;
            _Inside = startInside;
            _TrimNextReasoning = startInside;
        }

        /// <summary>
        /// Split a complete output in one call.
        /// </summary>
        /// <param name="text">Model output; null is treated as empty.</param>
        /// <param name="startInside">True when the prompt opened a reasoning block.</param>
        /// <returns>The split output. Content has surrounding whitespace trimmed.</returns>
        public static ReasoningSegment Split(string text, bool startInside = false)
        {
            ReasoningSplitter splitter = new ReasoningSplitter(startInside);
            ReasoningSegment first = splitter.Process(text ?? String.Empty);
            ReasoningSegment rest = splitter.Flush();
            return new ReasoningSegment((first.Content + rest.Content).Trim(), (first.Reasoning + rest.Reasoning).Trim());
        }

        /// <summary>
        /// True when a rendered prompt ends by opening a reasoning block, so the model's output starts inside it.
        /// </summary>
        /// <param name="prompt">Rendered prompt.</param>
        /// <returns>True when the prompt ends with <c>&lt;think&gt;</c> (ignoring trailing whitespace).</returns>
        public static bool PromptOpensReasoning(string prompt)
        {
            if (String.IsNullOrEmpty(prompt)) return false;
            return prompt.TrimEnd().EndsWith("<think>", StringComparison.Ordinal);
        }

        /// <summary>
        /// True when a Jinja chat template's generation prompt opens a reasoning block, as Qwen3.5, Qwen4 and
        /// DeepSeek-R1 templates do by emitting <c>&lt;think&gt;</c> after the assistant header. llama.cpp's built-in
        /// template formatter renders such templates as their base format without the opening tag, so callers
        /// append it to keep the prompt faithful to the template. Only string literals after the last
        /// <c>add_generation_prompt</c> reference are inspected; a literal that both opens and closes the block
        /// (Qwen3's disabled-thinking prefill) does not count.
        /// </summary>
        /// <param name="chatTemplate">The GGUF <c>tokenizer.chat_template</c> text; null or empty returns false.</param>
        /// <returns>True when the generation prompt opens a reasoning block.</returns>
        public static bool TemplateGenerationOpensReasoning(string chatTemplate)
        {
            if (String.IsNullOrEmpty(chatTemplate)) return false;
            int start = chatTemplate.LastIndexOf("add_generation_prompt", StringComparison.Ordinal);
            if (start < 0) return false;

            int index = start;
            while (index < chatTemplate.Length)
            {
                char quote = chatTemplate[index];
                if (quote != '\'' && quote != '"')
                {
                    index++;
                    continue;
                }

                int end = index + 1;
                while (end < chatTemplate.Length && chatTemplate[end] != quote)
                {
                    if (chatTemplate[end] == '\\') end++;
                    end++;
                }
                if (end >= chatTemplate.Length) return false;

                string literal = chatTemplate.Substring(index + 1, end - index - 1);
                if (literal.Contains("<think>", StringComparison.Ordinal) && !literal.Contains("</think>", StringComparison.Ordinal))
                    return true;
                index = end + 1;
            }

            return false;
        }

        /// <summary>
        /// Prepare a rendered prompt so the model answers without reasoning. When the prompt already opens a
        /// <c>&lt;think&gt;</c> block, the block is closed; otherwise, when the model's template uses
        /// <c>&lt;think&gt;</c> tags, an empty reasoning block is appended (as Qwen3's <c>enable_thinking=false</c>
        /// does). Other prompts are returned unchanged.
        /// </summary>
        /// <param name="prompt">Rendered prompt; null is treated as empty.</param>
        /// <param name="templateUsesThinkingTags">True when the model's chat template uses <c>&lt;think&gt;</c> tags.</param>
        /// <returns>The prompt to generate from.</returns>
        public static string SuppressReasoning(string prompt, bool templateUsesThinkingTags)
        {
            string text = prompt ?? String.Empty;
            if (PromptOpensReasoning(text)) return text + "\n\n</think>\n\n";
            if (templateUsesThinkingTags && text.Length > 0) return text + "<think>\n\n</think>\n\n";
            return text;
        }

        /// <summary>
        /// Process the next piece of output.
        /// </summary>
        /// <param name="token">Output text; null is treated as empty.</param>
        /// <returns>The content and reasoning that can be released now.</returns>
        public ReasoningSegment Process(string token)
        {
            if (!String.IsNullOrEmpty(token)) _Buffer.Append(token);
            StringBuilder content = new StringBuilder();
            StringBuilder reasoning = new StringBuilder();

            while (_Buffer.Length > 0)
            {
                string buffered = _Buffer.ToString();
                string tag = _Inside ? _Close : _Open;
                int index = buffered.IndexOf(tag, StringComparison.Ordinal);

                if (index >= 0)
                {
                    Emit(buffered.Substring(0, index), content, reasoning);
                    _Buffer.Clear();
                    _Buffer.Append(buffered.Substring(index + tag.Length));
                    _Inside = !_Inside;
                    if (_Inside) _TrimNextReasoning = true;
                    else _TrimNextContent = true;
                    continue;
                }

                int hold = PartialSuffixLength(buffered, tag);
                Emit(buffered.Substring(0, buffered.Length - hold), content, reasoning);
                _Buffer.Clear();
                if (hold > 0) _Buffer.Append(buffered.Substring(buffered.Length - hold));
                break;
            }

            return new ReasoningSegment(content.ToString(), reasoning.ToString());
        }

        /// <summary>
        /// Release any held-back text at the end of generation. An unclosed reasoning block is returned as reasoning.
        /// </summary>
        /// <returns>The remaining content and reasoning.</returns>
        public ReasoningSegment Flush()
        {
            StringBuilder content = new StringBuilder();
            StringBuilder reasoning = new StringBuilder();
            Emit(_Buffer.ToString(), content, reasoning);
            _Buffer.Clear();
            return new ReasoningSegment(content.ToString(), reasoning.ToString());
        }

        private void Emit(string text, StringBuilder content, StringBuilder reasoning)
        {
            if (text.Length == 0) return;
            if (_Inside)
            {
                if (_TrimNextReasoning)
                {
                    text = text.TrimStart();
                    if (text.Length == 0) return;
                    _TrimNextReasoning = false;
                }
                reasoning.Append(text);
            }
            else
            {
                if (_TrimNextContent)
                {
                    text = text.TrimStart();
                    if (text.Length == 0) return;
                    _TrimNextContent = false;
                }
                content.Append(text);
            }
        }

        private static int PartialSuffixLength(string text, string tag)
        {
            int max = Math.Min(tag.Length - 1, text.Length);
            for (int length = max; length > 0; length--)
            {
                if (String.CompareOrdinal(text, text.Length - length, tag, 0, length) == 0) return length;
            }
            return 0;
        }
    }
}
