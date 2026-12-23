namespace SharpAI.Http
{
    using System;
    using System.Collections.Generic;
    using SharpAI.Prompts;
    using SharpAI.Tools;

    /// <summary>
    /// What to generate for one chat turn: the conversation, the tools on offer, and the sampling budget. Used by
    /// <see cref="ChatGeneration"/>. Not thread-safe; build one per request.
    /// </summary>
    public sealed class ChatGenerationOptions
    {
        /// <summary>
        /// Conversation in prompt order. Never null. <see cref="ChatGeneration.Prepare"/> may add a tool instruction to it.
        /// </summary>
        /// <exception cref="ArgumentNullException">Thrown when set to null.</exception>
        public List<ChatMessage> Messages
        {
            get { return _Messages; }
            set { _Messages = value ?? throw new ArgumentNullException(nameof(Messages)); }
        }

        /// <summary>
        /// Tools the model may call. Never null; empty offers none.
        /// </summary>
        /// <exception cref="ArgumentNullException">Thrown when set to null.</exception>
        public List<ToolDefinition> Tools
        {
            get { return _Tools; }
            set { _Tools = value ?? throw new ArgumentNullException(nameof(Tools)); }
        }

        /// <summary>
        /// False disables tool calling even when <see cref="Tools"/> is not empty (<c>tool_choice: "none"</c>). Default true.
        /// </summary>
        public bool ToolsAllowed
        {
            get { return _ToolsAllowed; }
            set { _ToolsAllowed = value; }
        }

        /// <summary>
        /// True when the model must call a tool (<c>tool_choice: "required"</c> or a named function). Default false.
        /// </summary>
        public bool ToolsRequired
        {
            get { return _ToolsRequired; }
            set { _ToolsRequired = value; }
        }

        /// <summary>
        /// The one function the model must call, or null.
        /// </summary>
        public string? RequiredToolName
        {
            get { return _RequiredToolName; }
            set { _RequiredToolName = value; }
        }

        /// <summary>
        /// True keeps only the first tool call (<c>parallel_tool_calls: false</c>). Default false.
        /// </summary>
        public bool SingleToolCall
        {
            get { return _SingleToolCall; }
            set { _SingleToolCall = value; }
        }

        /// <summary>
        /// Maximum tokens to generate. Minimum 0, where 0 uses the engine's configured default; default 128.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when negative.</exception>
        public int MaxTokens
        {
            get { return _MaxTokens; }
            set
            {
                if (value < 0) throw new ArgumentOutOfRangeException(nameof(MaxTokens), "The maximum output token count must not be negative.");
                _MaxTokens = value;
            }
        }

        /// <summary>
        /// True lowers <see cref="MaxTokens"/> to the context space left after a text-only prompt instead of failing,
        /// for callers that did not ask for a specific budget. Default false.
        /// </summary>
        public bool FitMaxTokensToContext
        {
            get { return _FitMaxTokensToContext; }
            set { _FitMaxTokensToContext = value; }
        }

        /// <summary>
        /// Sampling temperature. Minimum 0; default 0.6.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when negative or not a number.</exception>
        public float Temperature
        {
            get { return _Temperature; }
            set
            {
                if (Single.IsNaN(value) || value < 0) throw new ArgumentOutOfRangeException(nameof(Temperature), "Temperature must not be negative.");
                _Temperature = value;
            }
        }

        /// <summary>
        /// Stop sequences, or null for the chat defaults.
        /// </summary>
        public string[]? Stop
        {
            get { return _Stop; }
            set { _Stop = value; }
        }

        /// <summary>
        /// GBNF grammar constraining the answer (for example JSON mode), or null. Ignored when tools are enabled.
        /// </summary>
        public string? Grammar
        {
            get { return _Grammar; }
            set { _Grammar = value; }
        }

        /// <summary>
        /// How reasoning is treated. Default <see cref="ReasoningModeEnum.Split"/>.
        /// </summary>
        public ReasoningModeEnum ReasoningMode
        {
            get { return _ReasoningMode; }
            set { _ReasoningMode = value; }
        }

        private List<ChatMessage> _Messages = new List<ChatMessage>();
        private List<ToolDefinition> _Tools = new List<ToolDefinition>();
        private bool _ToolsAllowed = true;
        private bool _ToolsRequired;
        private string? _RequiredToolName;
        private bool _SingleToolCall;
        private int _MaxTokens = 128;
        private bool _FitMaxTokensToContext;
        private float _Temperature = 0.6f;
        private string[]? _Stop;
        private string? _Grammar;
        private ReasoningModeEnum _ReasoningMode = ReasoningModeEnum.Split;

        /// <summary>
        /// Create options with defaults.
        /// </summary>
        public ChatGenerationOptions()
        {
        }
    }
}
