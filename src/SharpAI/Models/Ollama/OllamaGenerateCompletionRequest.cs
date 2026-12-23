namespace SharpAI.Models.Ollama
{
    using System.Collections.Generic;
    using System.Text.Json.Serialization;

    /// <summary>
    /// Ollama generate completion request.
    /// </summary>
    public class OllamaGenerateCompletionRequest
    {
        /// <summary>
        /// Model name to use for generation (required).
        /// </summary>
        [JsonPropertyName("model")]
        public string Model { get; set; } = null;

        /// <summary>
        /// The prompt to generate a response for (required).
        /// </summary>
        [JsonPropertyName("prompt")]
        public string Prompt { get; set; } = null;

        /// <summary>
        /// Additional model parameters (optional). Never null; a default
        /// instance is substituted when the client omits the field or sends null.
        /// </summary>
        [JsonPropertyName("options")]
        public OllamaCompletionOptions Options
        {
            get => _Options;
            set => _Options = value ?? new OllamaCompletionOptions();
        }

        /// <summary>
        /// System message to use (overrides what is defined in the Modelfile) (optional).
        /// </summary>
        [JsonPropertyName("system")]
        public string System { get; set; } = null;

        /// <summary>
        /// The full prompt or prompt template (overrides what is defined in the Modelfile) (optional).
        /// </summary>
        [JsonPropertyName("template")]
        public string Template { get; set; } = null;

        /// <summary>
        /// The context from a previous request, used to keep a conversation going (optional).
        /// </summary>
        [JsonPropertyName("context")]
        public List<int> Context
        {
            get => _Context;
            set => _Context = (value != null ? value : new List<int>());
        }

        /// <summary>
        /// Enable streaming of generated text (optional, defaults to true).
        /// </summary>
        [JsonPropertyName("stream")]
        public bool? Stream { get; set; } = null;

        /// <summary>
        /// Text that follows the generated text, for fill-in-the-middle models (optional). Requires a model whose
        /// vocabulary defines fill-in-the-middle tokens.
        /// </summary>
        [JsonPropertyName("suffix")]
        public string Suffix { get; set; } = null;

        /// <summary>
        /// Reasoning control for thinking models (optional): <c>true</c>, <c>false</c>, or <c>"low"</c>,
        /// <c>"medium"</c>, <c>"high"</c>. When enabled, reasoning is returned separately in <c>thinking</c>; when
        /// <c>false</c>, it is suppressed. Null (default) returns any reasoning in <c>thinking</c>.
        /// </summary>
        [JsonPropertyName("think")]
        [JsonConverter(typeof(SharpAI.Serialization.OllamaThinkConverter))]
        public string Think { get; set; } = null;

        /// <summary>
        /// When true, the prompt is sent to the model exactly as given; when false or null (default), the prompt
        /// and <c>system</c> are formatted with the model's chat template, matching Ollama.
        /// </summary>
        [JsonPropertyName("raw")]
        public bool? Raw { get; set; } = null;

        /// <summary>
        /// Format to return the response in. Currently only "json" is supported (optional).
        /// </summary>
        [JsonPropertyName("format")]
        [JsonConverter(typeof(SharpAI.Serialization.RawJsonStringConverter))]
        public string Format { get; set; } = null;

        /// <summary>
        /// Base64-encoded images for multimodal models (optional).
        /// </summary>
        [JsonPropertyName("images")]
        public List<string> Images
        {
            get => _Images;
            set => _Images = (value != null ? value : new List<string>());
        }

        /// <summary>
        /// How long to keep the model loaded in memory after this request (optional; null uses the server default).
        /// Accepts a JSON number of seconds or a string: a number of seconds or a duration such as "5m", "1h30m", "300ms".
        /// 0 unloads the model when the request finishes; a negative value keeps it loaded indefinitely.
        /// Numbers are stored as their invariant string form; parse with <see cref="SharpAI.Helpers.KeepAliveParser.Parse"/>.
        /// </summary>
        [JsonPropertyName("keep_alive")]
        [JsonConverter(typeof(SharpAI.Serialization.KeepAliveJsonConverter))]
        public string KeepAlive { get; set; } = null;

        private List<int> _Context = new List<int>();
        private List<string> _Images = new List<string>();
        private OllamaCompletionOptions _Options = new OllamaCompletionOptions();

        /// <summary>
        /// Ollama generate completion request.
        /// </summary>
        public OllamaGenerateCompletionRequest()
        {
        }
    }
}