namespace SharpAI.Http
{
    using System;
    using System.Collections.Generic;
    using System.Text;
    using SharpAI.Helpers;
    using SharpAI.Tools;

    /// <summary>
    /// Routes generated tokens for one chat choice: reasoning is separated from the answer according to a
    /// <see cref="ReasoningModeEnum"/>, ordinary answer text is released as it arrives, and a tool call (when tools are
    /// available) is captured and parsed at the end instead of being streamed. One instance per choice; not thread-safe.
    /// </summary>
    public sealed class ChatStreamProcessor
    {
        /// <summary>
        /// All answer text released so far, including text released by <see cref="Finish"/>.
        /// </summary>
        public string Content
        {
            get { return _Content.ToString().Trim(); }
        }

        /// <summary>
        /// All reasoning released so far. Empty in <see cref="ReasoningModeEnum.Suppress"/> and <see cref="ReasoningModeEnum.Raw"/> modes.
        /// </summary>
        public string Reasoning
        {
            get { return _Reasoning.ToString().Trim(); }
        }

        /// <summary>
        /// Tool calls parsed by <see cref="Finish"/>. Never null; empty when the model made no tool call.
        /// </summary>
        public List<ParsedToolCall> ToolCalls
        {
            get { return _ToolCalls; }
        }

        private readonly ReasoningModeEnum _Mode;
        private readonly ReasoningSplitter? _Splitter;
        private readonly ToolCallStreamFilter? _Filter;
        private readonly bool _SingleToolCall;
        private readonly StringBuilder _Content = new StringBuilder();
        private readonly StringBuilder _Reasoning = new StringBuilder();
        private readonly List<ParsedToolCall> _ToolCalls = new List<ParsedToolCall>();
        private bool _Finished;

        /// <summary>
        /// Create a processor.
        /// </summary>
        /// <param name="mode">How to treat reasoning.</param>
        /// <param name="startInsideReasoning">True when the rendered prompt already opened a <c>&lt;think&gt;</c> block.</param>
        /// <param name="toolsEnabled">True when the model was offered tools.</param>
        /// <param name="singleToolCall">True to keep only the first tool call (OpenAI <c>parallel_tool_calls: false</c>).</param>
        public ChatStreamProcessor(ReasoningModeEnum mode, bool startInsideReasoning, bool toolsEnabled, bool singleToolCall = false)
        {
            _Mode = mode;
            _Splitter = mode == ReasoningModeEnum.Raw ? null : new ReasoningSplitter(startInsideReasoning);
            _Filter = toolsEnabled ? new ToolCallStreamFilter() : null;
            _SingleToolCall = singleToolCall;
        }

        /// <summary>
        /// Process one generated token.
        /// </summary>
        /// <param name="token">Generated text; null is treated as empty.</param>
        /// <returns>What can be sent now.</returns>
        /// <exception cref="InvalidOperationException">Thrown after <see cref="Finish"/>.</exception>
        public ChatDelta Process(string token)
        {
            if (_Finished) throw new InvalidOperationException("The processor has finished.");
            ReasoningSegment segment = _Splitter != null ? _Splitter.Process(token) : new ReasoningSegment(token, null);
            return Route(segment);
        }

        /// <summary>
        /// Release held-back text and parse any captured tool call. Call once, after the last token. When captured text
        /// does not parse as a tool call it is released as answer text.
        /// </summary>
        /// <returns>What can be sent now, before any tool calls.</returns>
        public ChatDelta Finish()
        {
            if (_Finished) return new ChatDelta(null, null) { IsFinal = true };
            ChatDelta last = Route(_Splitter != null ? _Splitter.Flush() : new ReasoningSegment());
            _Finished = true;
            string content = last.Content;

            if (_Filter != null)
            {
                content += _Filter.Flush();
                if (_Filter.Capturing)
                {
                    List<ParsedToolCall> calls = ToolCallParser.Parse(_Filter.Captured);
                    if (calls.Count > 0)
                    {
                        if (_SingleToolCall) _ToolCalls.Add(calls[0]);
                        else _ToolCalls.AddRange(calls);
                    }
                    else
                    {
                        content += _Filter.Captured;
                    }
                }
                _Content.Append(content.Substring(last.Content.Length));
            }

            return new ChatDelta(content, last.Reasoning) { IsFinal = true };
        }

        private ChatDelta Route(ReasoningSegment segment)
        {
            string reasoning = _Mode == ReasoningModeEnum.Split ? segment.Reasoning : String.Empty;
            string content = _Filter != null ? _Filter.Process(segment.Content) : segment.Content;
            _Reasoning.Append(reasoning);
            _Content.Append(content);
            return new ChatDelta(content, reasoning);
        }
    }
}
