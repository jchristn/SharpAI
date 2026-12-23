namespace SharpAI.Models.Ollama
{
    using System;
    using System.Collections.Generic;
    using System.Text.Json.Serialization;

    /// <summary>
    /// Ollama generate chat completion request.
    /// </summary>
    public class OllamaGenerateChatCompletionRequest
    {
        /// <summary>
        /// Model name to use for chat completion (required).
        /// </summary>
        [JsonPropertyName("model")]
        public string Model { get; set; } = null;

        /// <summary>
        /// Messages for the chat (required).
        /// </summary>
        [JsonPropertyName("messages")]
        public List<OllamaChatMessage> Messages { get; set; } = null;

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
        /// Format to return the response in. Currently only "json" is supported (optional).
        /// </summary>
        [JsonPropertyName("format")]
        [JsonConverter(typeof(SharpAI.Serialization.RawJsonStringConverter))]
        public string Format { get; set; } = null;

        /// <summary>
        /// The full prompt template (overrides what is defined in the Modelfile) (optional).
        /// </summary>
        [JsonPropertyName("template")]
        public string Template { get; set; } = null;

        /// <summary>
        /// Enable streaming of generated text (optional, defaults to true).
        /// </summary>
        [JsonPropertyName("stream")]
        public bool? Stream { get; set; } = null;

        /// <summary>
        /// How long to keep the model loaded in memory after this request (optional; null uses the server default).
        /// Accepts a JSON number of seconds or a string: a number of seconds or a duration such as "5m", "1h30m", "300ms".
        /// 0 unloads the model when the request finishes; a negative value keeps it loaded indefinitely.
        /// Numbers are stored as their invariant string form; parse with <see cref="SharpAI.Helpers.KeepAliveParser.Parse"/>.
        /// </summary>
        [JsonPropertyName("keep_alive")]
        [JsonConverter(typeof(SharpAI.Serialization.KeepAliveJsonConverter))]
        public string KeepAlive { get; set; } = null;

        /// <summary>
        /// Reasoning control for thinking models (optional): <c>true</c>, <c>false</c>, or an effort level
        /// <c>"low"</c>, <c>"medium"</c>, <c>"high"</c>, normalized to lower-case text. When enabled, reasoning is returned
        /// separately in <c>thinking</c>; when <c>false</c>, reasoning is suppressed. Null (default) returns any reasoning
        /// in <c>thinking</c> and keeps it out of the answer text, unless <c>options.display_thinking</c> is true.
        /// </summary>
        [JsonPropertyName("think")]
        [JsonConverter(typeof(SharpAI.Serialization.OllamaThinkConverter))]
        public string Think { get; set; } = null;

        /// <summary>
        /// Tools/functions available for the model to use (optional).
        /// </summary>
        [JsonPropertyName("tools")]
        public List<OllamaTool> Tools { get; set; } = null;

        private OllamaCompletionOptions _Options = new OllamaCompletionOptions();

        /// <summary>
        /// Ollama generate chat completion request.
        /// </summary>
        public OllamaGenerateChatCompletionRequest()
        {
        }
    }
}