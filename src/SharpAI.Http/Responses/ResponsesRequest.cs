namespace SharpAI.Http.Responses
{
    using System;
    using System.Collections.Generic;
    using System.Text.Json;
    using System.Text.Json.Nodes;
    using SharpAI.Grammars;
    using SharpAI.Tools;

    /// <summary>
    /// A parsed <c>POST /v1/responses</c> body (also used by <c>/v1/responses/input_tokens</c> and
    /// <c>/v1/responses/compact</c>). Unknown fields are ignored. Not thread-safe; one instance per request.
    /// </summary>
    public sealed class ResponsesRequest
    {
        #region Public-Members

        /// <summary>
        /// Model name. Never null.
        /// </summary>
        /// <exception cref="ArgumentNullException">Thrown when set to null.</exception>
        public string Model
        {
            get { return _Model; }
            set { _Model = value ?? throw new ArgumentNullException(nameof(Model)); }
        }

        /// <summary>
        /// Normalized input items (see <see cref="ResponsesInput"/>). Never null.
        /// </summary>
        /// <exception cref="ArgumentNullException">Thrown when set to null.</exception>
        public JsonArray Input
        {
            get { return _Input; }
            set { _Input = value ?? throw new ArgumentNullException(nameof(Input)); }
        }

        /// <summary>
        /// System instructions, or null.
        /// </summary>
        public string? Instructions
        {
            get { return _Instructions; }
            set { _Instructions = value; }
        }

        /// <summary>
        /// Function tools on offer. Never null.
        /// </summary>
        /// <exception cref="ArgumentNullException">Thrown when set to null.</exception>
        public List<ToolDefinition> Tools
        {
            get { return _Tools; }
            set { _Tools = value ?? throw new ArgumentNullException(nameof(Tools)); }
        }

        /// <summary>
        /// Tools as echoed in the response object. Never null.
        /// </summary>
        /// <exception cref="ArgumentNullException">Thrown when set to null.</exception>
        public JsonArray ToolsJson
        {
            get { return _ToolsJson; }
            set { _ToolsJson = value ?? throw new ArgumentNullException(nameof(ToolsJson)); }
        }

        /// <summary>
        /// <c>tool_choice</c> as echoed in the response object. Never null; default <c>"auto"</c>.
        /// </summary>
        /// <exception cref="ArgumentNullException">Thrown when set to null.</exception>
        public JsonNode ToolChoice
        {
            get { return _ToolChoice; }
            set { _ToolChoice = value ?? throw new ArgumentNullException(nameof(ToolChoice)); }
        }

        /// <summary>
        /// False when <c>tool_choice</c> is <c>"none"</c>.
        /// </summary>
        public bool ToolsAllowed
        {
            get { return _ToolsAllowed; }
            set { _ToolsAllowed = value; }
        }

        /// <summary>
        /// True when <c>tool_choice</c> requires a call.
        /// </summary>
        public bool ToolsRequired
        {
            get { return _ToolsRequired; }
            set { _ToolsRequired = value; }
        }

        /// <summary>
        /// The function <c>tool_choice</c> names, or null.
        /// </summary>
        public string? RequiredToolName
        {
            get { return _RequiredToolName; }
            set { _RequiredToolName = value; }
        }

        /// <summary>
        /// <c>parallel_tool_calls</c>; default true.
        /// </summary>
        public bool ParallelToolCalls
        {
            get { return _ParallelToolCalls; }
            set { _ParallelToolCalls = value; }
        }

        /// <summary>
        /// <c>max_output_tokens</c>, or null for the host default. At least 1 when set.
        /// </summary>
        public int? MaxOutputTokens
        {
            get { return _MaxOutputTokens; }
            set { _MaxOutputTokens = value; }
        }

        /// <summary>
        /// <c>temperature</c> (0 to 2), or null.
        /// </summary>
        public float? Temperature
        {
            get { return _Temperature; }
            set { _Temperature = value; }
        }

        /// <summary>
        /// <c>top_p</c> (0 to 1), or null.
        /// </summary>
        public float? TopP
        {
            get { return _TopP; }
            set { _TopP = value; }
        }

        /// <summary>
        /// <c>reasoning.effort</c>: none, minimal, low, medium, high, or xhigh; null when not given.
        /// </summary>
        public string? ReasoningEffort
        {
            get { return _ReasoningEffort; }
            set { _ReasoningEffort = value; }
        }

        /// <summary>
        /// <c>reasoning.summary</c>, or null.
        /// </summary>
        public string? ReasoningSummary
        {
            get { return _ReasoningSummary; }
            set { _ReasoningSummary = value; }
        }

        /// <summary>
        /// <c>text</c> configuration as echoed in the response object. Never null.
        /// </summary>
        /// <exception cref="ArgumentNullException">Thrown when set to null.</exception>
        public JsonObject Text
        {
            get { return _Text; }
            set { _Text = value ?? throw new ArgumentNullException(nameof(Text)); }
        }

        /// <summary>
        /// GBNF grammar for <c>text.format</c> json_object or json_schema, or null for plain text.
        /// </summary>
        public string? Grammar
        {
            get { return _Grammar; }
            set { _Grammar = value; }
        }

        /// <summary>
        /// <c>stream</c>; default false.
        /// </summary>
        public bool Stream
        {
            get { return _Stream; }
            set { _Stream = value; }
        }

        /// <summary>
        /// <c>store</c>; default true, as in OpenAI.
        /// </summary>
        public bool Store
        {
            get { return _Store; }
            set { _Store = value; }
        }

        /// <summary>
        /// <c>previous_response_id</c>, or null.
        /// </summary>
        public string? PreviousResponseId
        {
            get { return _PreviousResponseId; }
            set { _PreviousResponseId = value; }
        }

        /// <summary>
        /// <c>metadata</c> (string values, at most 16 keys). Never null.
        /// </summary>
        /// <exception cref="ArgumentNullException">Thrown when set to null.</exception>
        public JsonObject Metadata
        {
            get { return _Metadata; }
            set { _Metadata = value ?? throw new ArgumentNullException(nameof(Metadata)); }
        }

        /// <summary>
        /// <c>user</c>, or null.
        /// </summary>
        public string? User
        {
            get { return _User; }
            set { _User = value; }
        }

        /// <summary>
        /// <c>truncation</c>: disabled (default) or auto. Never null.
        /// </summary>
        /// <exception cref="ArgumentNullException">Thrown when set to null.</exception>
        public string Truncation
        {
            get { return _Truncation; }
            set { _Truncation = value ?? throw new ArgumentNullException(nameof(Truncation)); }
        }

        /// <summary>
        /// <c>include</c>; accepted and echoed nowhere. Never null.
        /// </summary>
        /// <exception cref="ArgumentNullException">Thrown when set to null.</exception>
        public List<string> Include
        {
            get { return _Include; }
            set { _Include = value ?? throw new ArgumentNullException(nameof(Include)); }
        }

        /// <summary>
        /// <c>background</c>; background mode is not supported.
        /// </summary>
        public bool Background
        {
            get { return _Background; }
            set { _Background = value; }
        }

        /// <summary>
        /// <c>seed</c>, or null.
        /// </summary>
        public int? Seed
        {
            get { return _Seed; }
            set { _Seed = value; }
        }

        #endregion

        #region Private-Members

        private static readonly string[] _Efforts = new string[] { "none", "minimal", "low", "medium", "high", "xhigh" };
        private string _Model = String.Empty;
        private JsonArray _Input = new JsonArray();
        private string? _Instructions = null;
        private List<ToolDefinition> _Tools = new List<ToolDefinition>();
        private JsonArray _ToolsJson = new JsonArray();
        private JsonNode _ToolChoice = JsonValue.Create("auto")!;
        private bool _ToolsAllowed = true;
        private bool _ToolsRequired = false;
        private string? _RequiredToolName = null;
        private bool _ParallelToolCalls = true;
        private int? _MaxOutputTokens = null;
        private float? _Temperature = null;
        private float? _TopP = null;
        private string? _ReasoningEffort = null;
        private string? _ReasoningSummary = null;
        private JsonObject _Text = new JsonObject { ["format"] = new JsonObject { ["type"] = "text" } };
        private string? _Grammar = null;
        private bool _Stream = false;
        private bool _Store = true;
        private string? _PreviousResponseId = null;
        private JsonObject _Metadata = new JsonObject();
        private string? _User = null;
        private string _Truncation = "disabled";
        private List<string> _Include = new List<string>();
        private bool _Background = false;
        private int? _Seed = null;

        #endregion

        #region Constructors-and-Factories

        /// <summary>
        /// Create an empty request.
        /// </summary>
        public ResponsesRequest()
        {
        }

        /// <summary>
        /// Combined instructions for the model: <see cref="Instructions"/> plus, for a <c>json_schema</c> text format, the
        /// schema the answer must follow (the grammar enforces JSON syntax only, so the schema is stated in the prompt).
        /// Null when there is nothing to say.
        /// </summary>
        public string? EffectiveInstructions
        {
            get
            {
                string? schemaHint = null;
                JsonObject? format = _Text["format"] as JsonObject;
                if (format != null && format["type"] is JsonValue type && type.TryGetValue(out string? kind))
                {
                    if (kind == "json_schema" && format["schema"] is JsonObject schema)
                        schemaHint = "Respond only with a JSON object that conforms to this JSON schema:\n" + ResponsesJson.Serialize(schema);
                    else if (kind == "json_object")
                        schemaHint = "Respond only with a JSON object.";
                }
                if (schemaHint == null) return Instructions;
                return String.IsNullOrWhiteSpace(Instructions) ? schemaHint : Instructions + "\n\n" + schemaHint;
            }
        }

        /// <summary>
        /// Parse a request body.
        /// </summary>
        /// <param name="body">JSON body.</param>
        /// <returns>The request.</returns>
        /// <exception cref="ArgumentException">Thrown for a missing model or a malformed field.</exception>
        /// <exception cref="NotSupportedException">Thrown for hosted (non-function) tools, background mode, or item references.</exception>
        public static ResponsesRequest Parse(string? body)
        {
            JsonObject root = ResponsesJson.ParseObject(body);
            ResponsesRequest request = new ResponsesRequest();

            string? model = ResponsesJson.GetString(root, "model");
            if (String.IsNullOrWhiteSpace(model)) throw new ArgumentException("you must provide a model parameter");
            request.Model = model;
            request.Input = ResponsesInput.Normalize(root["input"]);
            request.Instructions = ResponsesJson.GetString(root, "instructions");
            ParseTools(root, request);
            ParseToolChoice(root["tool_choice"], request);
            request.ParallelToolCalls = ResponsesJson.GetBool(root, "parallel_tool_calls") ?? true;

            int? maxOutput = ResponsesJson.GetInt(root, "max_output_tokens");
            if (maxOutput.HasValue && maxOutput.Value < 1) throw new ArgumentException("'max_output_tokens' must be at least 1.");
            request.MaxOutputTokens = maxOutput;

            float? temperature = ResponsesJson.GetFloat(root, "temperature");
            if (temperature.HasValue && (temperature.Value < 0 || temperature.Value > 2)) throw new ArgumentException("'temperature' must be between 0 and 2.");
            request.Temperature = temperature;
            float? topP = ResponsesJson.GetFloat(root, "top_p");
            if (topP.HasValue && (topP.Value < 0 || topP.Value > 1)) throw new ArgumentException("'top_p' must be between 0 and 1.");
            request.TopP = topP;

            JsonObject? reasoning = ResponsesJson.GetObject(root, "reasoning");
            if (reasoning != null)
            {
                string? effort = ResponsesJson.GetString(reasoning, "effort");
                if (effort != null && Array.IndexOf(_Efforts, effort) < 0)
                    throw new ArgumentException("'reasoning.effort' must be one of none, minimal, low, medium, high, xhigh.");
                request.ReasoningEffort = effort;
                request.ReasoningSummary = ResponsesJson.GetString(reasoning, "summary");
            }

            ParseText(root, request);
            request.Stream = ResponsesJson.GetBool(root, "stream") ?? false;
            request.Store = ResponsesJson.GetBool(root, "store") ?? true;
            string? previous = ResponsesJson.GetString(root, "previous_response_id");
            request.PreviousResponseId = String.IsNullOrWhiteSpace(previous) ? null : previous;
            ParseMetadata(root, request);
            request.User = ResponsesJson.GetString(root, "user");
            string? truncation = ResponsesJson.GetString(root, "truncation");
            if (truncation != null && truncation != "disabled" && truncation != "auto") throw new ArgumentException("'truncation' must be 'disabled' or 'auto'.");
            request.Truncation = truncation ?? "disabled";
            JsonArray? include = ResponsesJson.GetArray(root, "include");
            if (include != null)
            {
                foreach (JsonNode? entry in include)
                {
                    if (entry is JsonValue value && value.TryGetValue(out string? text) && !String.IsNullOrEmpty(text)) request.Include.Add(text);
                }
            }
            request.Background = ResponsesJson.GetBool(root, "background") ?? false;
            if (request.Background) throw new NotSupportedException("Background responses are not supported by SharpAI. Omit 'background' or set it to false.");
            request.Seed = ResponsesJson.GetInt(root, "seed");
            return request;
        }

        #endregion

        #region Private-Methods

        private static void ParseTools(JsonObject root, ResponsesRequest request)
        {
            JsonArray? tools = ResponsesJson.GetArray(root, "tools");
            if (tools == null) return;
            HashSet<string> names = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < tools.Count; i++)
            {
                if (tools[i] is not JsonObject tool) throw new ArgumentException("tools[" + i + "] must be an object.");
                string? type = ResponsesJson.GetString(tool, "type");
                if (type != "function")
                    throw new NotSupportedException("Tool type '" + (type ?? "(missing)") + "' is not supported; SharpAI runs function tools only (type \"function\"). Hosted tools such as web_search, file_search, code_interpreter, computer_use, image_generation, and mcp are not available.");

                // Responses tools are flat; accept the Chat Completions nesting too.
                JsonObject source = tool["function"] as JsonObject ?? tool;
                string? name = ResponsesJson.GetString(source, "name");
                if (String.IsNullOrWhiteSpace(name)) throw new ArgumentException("tools[" + i + "] needs a 'name'.");
                if (!names.Add(name)) throw new ArgumentException("Duplicate function tool name '" + name + "'.");
                string description = ResponsesJson.GetString(source, "description") ?? String.Empty;
                JsonNode? parameters = source["parameters"];
                if (parameters != null && parameters is not JsonObject) throw new ArgumentException("tools[" + i + "].parameters must be a JSON Schema object.");
                bool strict = ResponsesJson.GetBool(source, "strict") ?? true;

                request.Tools.Add(new ToolDefinition(name, description, parameters == null ? null : ResponsesJson.Serialize(parameters)));
                request.ToolsJson.Add(new JsonObject
                {
                    ["type"] = "function",
                    ["name"] = name,
                    ["description"] = description.Length == 0 ? null : description,
                    ["parameters"] = parameters?.DeepClone(),
                    ["strict"] = strict
                });
            }
        }

        private static void ParseToolChoice(JsonNode? choice, ResponsesRequest request)
        {
            if (choice == null) return;
            if (choice is JsonValue value && value.TryGetValue(out string? text))
            {
                if (text != "auto" && text != "none" && text != "required") throw new ArgumentException("'tool_choice' must be auto, none, required, or {\"type\": \"function\", \"name\": ...}.");
                request.ToolChoice = text;
                request.ToolsAllowed = text != "none";
                request.ToolsRequired = text == "required";
                return;
            }
            if (choice is not JsonObject obj) throw new ArgumentException("'tool_choice' must be a string or an object.");
            string? type = ResponsesJson.GetString(obj, "type");
            if (type == "function")
            {
                string? name = ResponsesJson.GetString(obj, "name") ?? (obj["function"] is JsonObject function ? ResponsesJson.GetString(function, "name") : null);
                if (String.IsNullOrWhiteSpace(name)) throw new ArgumentException("'tool_choice' of type function needs a 'name'.");
                request.RequiredToolName = name;
                request.ToolsRequired = true;
                request.ToolChoice = new JsonObject { ["type"] = "function", ["name"] = name };
                return;
            }
            if (type == "allowed_tools")
            {
                string mode = ResponsesJson.GetString(obj, "mode") ?? "auto";
                request.ToolsRequired = mode == "required";
                request.ToolChoice = obj.DeepClone();
                return;
            }
            throw new NotSupportedException("tool_choice type '" + (type ?? "(missing)") + "' is not supported; use auto, none, required, or a function.");
        }

        private static void ParseText(JsonObject root, ResponsesRequest request)
        {
            JsonObject? text = ResponsesJson.GetObject(root, "text");
            if (text == null) return;
            JsonObject echo = (JsonObject)text.DeepClone();
            JsonObject? format = ResponsesJson.GetObject(text, "format");
            if (format == null)
            {
                echo["format"] = new JsonObject { ["type"] = "text" };
            }
            else
            {
                string? type = ResponsesJson.GetString(format, "type");
                if (type != "text" && type != "json_object" && type != "json_schema")
                    throw new ArgumentException("'text.format.type' must be text, json_object, or json_schema.");
                if (type == "json_schema" && format["schema"] is not JsonObject)
                    throw new ArgumentException("'text.format.schema' must be a JSON Schema object when type is json_schema.");
                if (type != "text") request.Grammar = JsonGrammar.GenericJson;
            }
            request.Text = echo;
        }

        private static void ParseMetadata(JsonObject root, ResponsesRequest request)
        {
            JsonObject? metadata = ResponsesJson.GetObject(root, "metadata");
            if (metadata == null) return;
            if (metadata.Count > 16) throw new ArgumentException("'metadata' may have at most 16 keys.");
            foreach (KeyValuePair<string, JsonNode?> entry in metadata)
            {
                if (entry.Key.Length > 64) throw new ArgumentException("'metadata' keys must be at most 64 characters.");
                if (entry.Value is not JsonValue value || !value.TryGetValue(out string? text)) throw new ArgumentException("'metadata' values must be strings.");
                if (text != null && text.Length > 512) throw new ArgumentException("'metadata' values must be at most 512 characters.");
            }
            request.Metadata = (JsonObject)metadata.DeepClone();
        }

        #endregion
    }
}
