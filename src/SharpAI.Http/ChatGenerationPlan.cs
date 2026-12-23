namespace SharpAI.Http
{
    using System;
    using System.Collections.Generic;
    using SharpAI.Prompts;

    /// <summary>
    /// A rendered, context-checked chat prompt ready for <see cref="ChatGeneration.RunAsync"/>. Produced by
    /// <see cref="ChatGeneration.Prepare"/>; may be run several times (for example once per choice). Treat as immutable.
    /// </summary>
    public sealed class ChatGenerationPlan
    {
        /// <summary>
        /// Rendered prompt. Never null.
        /// </summary>
        public string Prompt
        {
            get { return _Prompt; }
            set { _Prompt = value ?? String.Empty; }
        }

        /// <summary>
        /// Media in marker order. Never null.
        /// </summary>
        public List<MediaInput> Media
        {
            get { return _Media; }
            set { _Media = value ?? new List<MediaInput>(); }
        }

        /// <summary>
        /// True when the prompt already opened a reasoning block.
        /// </summary>
        public bool StartInsideReasoning
        {
            get { return _StartInsideReasoning; }
            set { _StartInsideReasoning = value; }
        }

        /// <summary>
        /// True when the model was offered tools and tool calls will be parsed.
        /// </summary>
        public bool ToolsEnabled
        {
            get { return _ToolsEnabled; }
            set { _ToolsEnabled = value; }
        }

        /// <summary>
        /// True keeps only the first tool call.
        /// </summary>
        public bool SingleToolCall
        {
            get { return _SingleToolCall; }
            set { _SingleToolCall = value; }
        }

        /// <summary>
        /// How reasoning is treated.
        /// </summary>
        public ReasoningModeEnum ReasoningMode
        {
            get { return _ReasoningMode; }
            set { _ReasoningMode = value; }
        }

        /// <summary>
        /// Maximum tokens to generate; 0 uses the engine default. Never negative.
        /// </summary>
        public int MaxTokens
        {
            get { return _MaxTokens; }
            set { _MaxTokens = Math.Max(0, value); }
        }

        /// <summary>
        /// Sampling temperature.
        /// </summary>
        public float Temperature
        {
            get { return _Temperature; }
            set { _Temperature = value; }
        }

        /// <summary>
        /// Stop sequences, or null.
        /// </summary>
        public string[]? Stop
        {
            get { return _Stop; }
            set { _Stop = value; }
        }

        /// <summary>
        /// GBNF grammar, or null.
        /// </summary>
        public string? Grammar
        {
            get { return _Grammar; }
            set { _Grammar = value; }
        }

        private string _Prompt = String.Empty;
        private List<MediaInput> _Media = new List<MediaInput>();
        private bool _StartInsideReasoning;
        private bool _ToolsEnabled;
        private bool _SingleToolCall;
        private ReasoningModeEnum _ReasoningMode = ReasoningModeEnum.Split;
        private int _MaxTokens = 128;
        private float _Temperature = 0.6f;
        private string[]? _Stop;
        private string? _Grammar;

        /// <summary>
        /// Create an empty plan.
        /// </summary>
        public ChatGenerationPlan()
        {
        }
    }
}
