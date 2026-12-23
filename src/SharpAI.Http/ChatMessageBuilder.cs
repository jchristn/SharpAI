namespace SharpAI.Http
{
    using System;
    using System.Collections.Generic;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using SharpAI.Models.OpenAI;
    using SharpAI.Prompts;
    using SharpAI.Tools;
    using WatsonWebserver.Core;

    /// <summary>
    /// Builds prompt messages from OpenAI-style message content: text, inline images and audio, and files sent inline or
    /// by uploaded file id. Shared by Chat Completions and the Responses API. Stateless and thread-safe.
    /// </summary>
    public static class ChatMessageBuilder
    {
        #region Public-Methods

        /// <summary>
        /// Convert Chat Completions messages to prompt messages. Content arrays are parsed into text plus media; assistant
        /// tool calls are replayed in the <c>&lt;tool_call&gt;</c> format; tool results become <c>&lt;tool_response&gt;</c>
        /// user turns that name the tool, found from the <c>tool_call_id</c> of the earlier assistant call.
        /// </summary>
        /// <param name="source">Messages; null entries are skipped.</param>
        /// <param name="files">Resolver for <c>file_id</c> parts, or null when the host has no file storage.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>Prompt messages. Never null.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="source"/> is null.</exception>
        /// <exception cref="ArgumentException">Thrown for malformed content.</exception>
        /// <exception cref="NotSupportedException">Thrown for unsupported inputs such as remote URLs or file ids without a resolver.</exception>
        public static async Task<List<ChatMessage>> FromOpenAIAsync(List<OpenAIChatMessage> source, IInputFileResolver? files, CancellationToken token)
        {
            ArgumentNullException.ThrowIfNull(source);
            List<ChatMessage> messages = new List<ChatMessage>();
            Dictionary<string, string> toolNames = new Dictionary<string, string>(StringComparer.Ordinal);

            foreach (OpenAIChatMessage msg in source)
            {
                if (msg == null) continue;
                OpenAIMessageContent content = OpenAIContentParser.Parse(msg.Content);
                string role = String.IsNullOrEmpty(msg.Role) ? "user" : msg.Role;

                if (role == "tool")
                {
                    string? toolName = msg.Name;
                    if (String.IsNullOrEmpty(toolName) && !String.IsNullOrEmpty(msg.ToolCallId)) toolNames.TryGetValue(msg.ToolCallId, out toolName);
                    ToolHistoryRenderer.AddResult(messages, toolName, content.Text);
                    continue;
                }

                ChatMessage message = new ChatMessage { Role = role, Content = content.Text ?? String.Empty, Timestamp = DateTime.UtcNow };
                await AddContentAsync(message, content, files, token).ConfigureAwait(false);
                if (role == "assistant" && msg.ToolCalls != null && msg.ToolCalls.Count > 0)
                {
                    List<ParsedToolCall> calls = new List<ParsedToolCall>();
                    foreach (OpenAIToolCall call in msg.ToolCalls)
                    {
                        if (call?.Function == null || String.IsNullOrEmpty(call.Function.Name)) continue;
                        calls.Add(new ParsedToolCall { Name = call.Function.Name, ArgumentsJson = call.Function.Arguments });
                        if (!String.IsNullOrEmpty(call.Id)) toolNames[call.Id] = call.Function.Name;
                    }
                    message.Content = ToolHistoryRenderer.RenderAssistant(message.Content, calls);
                }
                messages.Add(message);
            }

            return messages;
        }

        /// <summary>
        /// Attach parsed media and file parts to a message: images and audio become <see cref="ChatMessage.Media"/>, text
        /// files are appended to <see cref="ChatMessage.Content"/>.
        /// </summary>
        /// <param name="message">Message whose text is already set; must not be null.</param>
        /// <param name="content">Parsed content; must not be null.</param>
        /// <param name="files">Resolver for <c>file_id</c> parts, or null when the host has no file storage.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>Task.</returns>
        /// <exception cref="ArgumentNullException">Thrown when an argument is null.</exception>
        /// <exception cref="NotSupportedException">Thrown for remote URLs, unsupported file types, or file ids without a resolver.</exception>
        /// <exception cref="WebserverException">Thrown with <see cref="ApiResultEnum.NotFound"/> for an unknown file id.</exception>
        public static async Task AddContentAsync(ChatMessage message, OpenAIMessageContent content, IInputFileResolver? files, CancellationToken token)
        {
            ArgumentNullException.ThrowIfNull(message);
            ArgumentNullException.ThrowIfNull(content);
            if (content.Media.Count == 0) return;

            StringBuilder text = new StringBuilder(message.Content ?? String.Empty);
            foreach (OpenAIContentMedia part in content.Media)
            {
                token.ThrowIfCancellationRequested();
                if (part.Kind == "file" || !String.IsNullOrEmpty(part.FileId))
                {
                    InputFileContent file = await ResolveFileAsync(part, files, token).ConfigureAwait(false);
                    InputFileKindEnum kind = InputFileClassifier.Classify(file);
                    if (part.Kind == "image" && kind != InputFileKindEnum.Image)
                        throw new ArgumentException("File '" + part.FileId + "' is not an image (PNG, JPEG, GIF, WEBP, or BMP).");
                    if (kind == InputFileKindEnum.Unsupported)
                        throw new NotSupportedException("The type of file '" + DisplayName(part, file) + "' (" + file.MediaType + ") is not supported as model input. Supported: images, audio, and UTF-8 text files such as .txt, .md, .csv, and .json.");
                    if (kind == InputFileKindEnum.Text)
                    {
                        if (text.Length > 0) text.Append("\n\n");
                        text.Append(InputFileClassifier.ToPromptText(file));
                        continue;
                    }
                    AddMedia(message, InputFileClassifier.ToMedia(file));
                    continue;
                }
                AddMedia(message, ToMediaInput(part));
            }
            message.Content = text.ToString();
        }

        /// <summary>
        /// Convert an inline image or audio part to media input.
        /// </summary>
        /// <param name="part">Part; must not be null.</param>
        /// <returns>Media input.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="part"/> is null.</exception>
        /// <exception cref="NotSupportedException">Thrown for remote image URLs.</exception>
        /// <exception cref="FormatException">Thrown for undecodable data.</exception>
        public static MediaInput ToMediaInput(OpenAIContentMedia part)
        {
            ArgumentNullException.ThrowIfNull(part);
            if (part.Kind == "audio")
            {
                string? format = String.IsNullOrEmpty(part.Format) ? null : part.Format.ToLowerInvariant();
                string? mediaType = format == null ? null : format == "mp3" ? "audio/mpeg" : "audio/" + format;
                return MediaInput.FromBase64(part.Data, mediaType);
            }

            if (part.Url != null && part.Url.StartsWith("data:", StringComparison.OrdinalIgnoreCase)) return MediaInput.FromBase64(part.Url);
            if (part.Url != null && (part.Url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || part.Url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)))
                throw new NotSupportedException("Remote image URLs are not fetched. Send the image inline as a data: URL (data:image/png;base64,...).");
            return MediaInput.FromBase64(part.Url ?? String.Empty);
        }

        /// <summary>
        /// Collect every message's media in prompt order.
        /// </summary>
        /// <param name="messages">Messages; must not be null.</param>
        /// <returns>Media list. Never null.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="messages"/> is null.</exception>
        public static List<MediaInput> CollectMedia(List<ChatMessage> messages)
        {
            ArgumentNullException.ThrowIfNull(messages);
            List<MediaInput> media = new List<MediaInput>();
            foreach (ChatMessage message in messages)
            {
                if (message.Media != null) media.AddRange(message.Media);
            }
            return media;
        }

        #endregion

        #region Private-Methods

        private static void AddMedia(ChatMessage message, MediaInput media)
        {
            if (message.Media == null) message.Media = new List<MediaInput>();
            message.Media.Add(media);
        }

        private static string DisplayName(OpenAIContentMedia part, InputFileContent file)
        {
            if (!String.IsNullOrEmpty(file.Filename)) return file.Filename;
            if (!String.IsNullOrEmpty(part.FileId)) return part.FileId;
            return "file";
        }

        private static async Task<InputFileContent> ResolveFileAsync(OpenAIContentMedia part, IInputFileResolver? files, CancellationToken token)
        {
            if (!String.IsNullOrEmpty(part.FileId))
            {
                if (files == null)
                    throw new NotSupportedException("file_id inputs need the SharpAI server, which stores uploads through /v1/files. Send the content inline instead (a data: URL, input_audio, or file_data).");
                InputFileContent? found = await files.ResolveAsync(part.FileId, token).ConfigureAwait(false);
                if (found == null) throw new WebserverException(ApiResultEnum.NotFound, "No such file: '" + part.FileId + "'.");
                return found;
            }

            if (!String.IsNullOrEmpty(part.FileData))
            {
                string payload = part.FileData.Trim();
                string? mediaType = null;
                if (payload.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
                {
                    int comma = payload.IndexOf(',');
                    if (comma < 0) throw new FormatException("file_data data URL is malformed: no ',' separates the header from the payload.");
                    string header = payload.Substring(5, comma - 5);
                    if (header.IndexOf(";base64", StringComparison.OrdinalIgnoreCase) < 0) throw new FormatException("file_data data URL must be base64-encoded.");
                    mediaType = header.Split(';')[0].Trim();
                    payload = payload.Substring(comma + 1);
                }
                byte[] data;
                try { data = Convert.FromBase64String(payload); }
                catch (FormatException ex) { throw new FormatException("file_data is not valid base64: " + ex.Message, ex); }
                if (data.Length == 0) throw new ArgumentException("file_data is empty.");
                return new InputFileContent { Data = data, MediaType = mediaType ?? "application/octet-stream", Filename = part.Filename ?? String.Empty };
            }

            throw new NotSupportedException("Remote file URLs (file_url) are not fetched. Upload the file to /v1/files or send it as file_data.");
        }

        #endregion
    }
}
