namespace SharpAI.Helpers
{
    using System;
    using System.Collections.Generic;

    /// <summary>
    /// Capabilities and cheap descriptive metadata detected from a GGUF model (and its optional multimodal
    /// projector) by <see cref="ModelCapabilityDetector"/>. Instances returned by the detector are copies and
    /// may be modified by the caller; an instance is not thread-safe for concurrent mutation.
    /// </summary>
    public class ModelCapabilityInfo
    {
        #region Public-Members

        /// <summary>
        /// Ollama capability names, in Ollama order: <c>completion</c>, <c>embedding</c>, <c>tools</c>,
        /// <c>insert</c>, <c>vision</c>, <c>audio</c>, <c>thinking</c>. Never null; may be empty.
        /// </summary>
        public List<string> Capabilities
        {
            get { return _Capabilities; }
            set { _Capabilities = value ?? new List<string>(); }
        }

        /// <summary>
        /// Embedded chat template (<c>tokenizer.chat_template</c>), or null when the model has none.
        /// </summary>
        public string ChatTemplate { get; set; } = null;

        /// <summary>
        /// Model architecture (<c>general.architecture</c>), or null when absent.
        /// </summary>
        public string Architecture { get; set; } = null;

        /// <summary>
        /// Trained context length (<c>&lt;architecture&gt;.context_length</c>), or null when absent.
        /// </summary>
        public long? ContextLength { get; set; } = null;

        /// <summary>
        /// Parameter count (<c>general.parameter_count</c>, else the tensor-derived count), or null when unknown.
        /// </summary>
        public long? ParameterCount { get; set; } = null;

        /// <summary>
        /// Full path of the multimodal projector (<c>mmproj*</c>) file found beside the model, or null.
        /// </summary>
        public string ProjectorPath { get; set; } = null;

        #endregion

        #region Private-Members

        private List<string> _Capabilities = new List<string>();

        #endregion

        #region Constructors-and-Factories

        /// <summary>
        /// Instantiate an empty capability report.
        /// </summary>
        public ModelCapabilityInfo()
        {
        }

        #endregion

        #region Public-Methods

        /// <summary>
        /// Whether the report lists a capability (case-insensitive).
        /// </summary>
        /// <param name="capability">Capability name such as <c>tools</c>.</param>
        /// <returns>True when listed.</returns>
        public bool Has(string capability)
        {
            if (String.IsNullOrEmpty(capability)) return false;
            return _Capabilities.Exists(c => String.Equals(c, capability, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>
        /// Create a deep copy.
        /// </summary>
        /// <returns>Copy.</returns>
        public ModelCapabilityInfo Clone()
        {
            return new ModelCapabilityInfo
            {
                Capabilities = new List<string>(_Capabilities),
                ChatTemplate = ChatTemplate,
                Architecture = Architecture,
                ContextLength = ContextLength,
                ParameterCount = ParameterCount,
                ProjectorPath = ProjectorPath
            };
        }

        #endregion
    }
}
