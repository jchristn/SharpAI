namespace SharpAI.Models.Ollama
{
    using System.Text.Json.Serialization;

    /// <summary>
    /// Ollama show model information request.
    /// </summary>
    public class OllamaShowModelInfoRequest
    {
        /// <summary>
        /// Name of the model to show (required). Ollama accepts the model name as either <c>model</c> (preferred) or
        /// <c>name</c> (legacy); both bind. When only one is supplied the other reads the same value, so serializing a
        /// request emits both properties for compatibility with older servers. When both are supplied and differ,
        /// <see cref="Model"/> wins. Null when neither is supplied; hosts reject that with HTTP 400.
        /// </summary>
        [JsonPropertyName("model")]
        public string Model
        {
            get => _Model ?? _Name;
            set => _Model = value;
        }

        /// <summary>
        /// Legacy alias for <see cref="Model"/>, serialized as <c>name</c>. Reads <see cref="Model"/> when not set explicitly.
        /// </summary>
        [JsonPropertyName("name")]
        public string Name
        {
            get => _Name ?? _Model;
            set => _Name = value;
        }

        /// <summary>
        /// Include verbose information about the model (optional).
        /// </summary>
        [JsonPropertyName("verbose")]
        public bool? Verbose { get; set; }

        private string _Model = null;
        private string _Name = null;

        /// <summary>
        /// Ollama show model information request.
        /// </summary>
        public OllamaShowModelInfoRequest()
        {
        }
    }
}