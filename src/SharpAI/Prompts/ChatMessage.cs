namespace SharpAI.Prompts
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Text;
    using System.Threading.Tasks;

    /// <summary>
    /// Represents a chat message with role, content, and timestamp information.
    /// Used for building conversation histories in chat completion scenarios.
    /// </summary>
    public class ChatMessage
    {
        /// <summary>
        /// Gets or sets the role of the message sender.
        /// Common values include "system", "user", and "assistant".
        /// </summary>
        public string Role { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets the content of the message.
        /// Contains the actual text content of the chat message.
        /// </summary>
        public string Content { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets the timestamp when the message was created.
        /// Defaults to the current UTC time when the ChatMessage instance is created.
        /// </summary>
        public DateTime Timestamp { get; set; } = DateTime.UtcNow;

        /// <summary>
        /// Gets or sets images or audio clips attached to this message for a multimodal model. May be null or
        /// empty (the default, null) for a text-only message. When rendered, one media marker per item is
        /// placed before the text (see <see cref="GetContentWithMediaMarkers(string)"/>).
        /// </summary>
        public List<MediaInput> Media { get; set; } = null;

        /// <summary>
        /// Represents a chat message with role, content, and timestamp information.
        /// Used for building conversation histories in chat completion scenarios.
        /// </summary>
        public ChatMessage()
        {

        }

        /// <summary>
        /// Gets the message content as it should be rendered into a prompt: when <see cref="Media"/> holds
        /// items, one <paramref name="marker"/> per item (concatenated, in order), then a newline, then the
        /// text. This matches how llama.cpp's MTMD tooling places media ahead of the user text. Without media
        /// the content is returned unchanged.
        /// </summary>
        /// <param name="marker">Media marker. Null or empty uses <see cref="MediaInput.DefaultMarker"/>.</param>
        /// <returns>The content with markers. Never null.</returns>
        public string GetContentWithMediaMarkers(string marker = null)
        {
            string text = Content ?? String.Empty;
            int count = Media == null ? 0 : Media.Count(m => m != null);
            if (count == 0) return text;

            string effectiveMarker = String.IsNullOrEmpty(marker) ? MediaInput.DefaultMarker : marker;
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < count; i++) sb.Append(effectiveMarker);
            if (text.Length > 0)
            {
                sb.Append('\n');
                sb.Append(text);
            }
            return sb.ToString();
        }

        /// <summary>
        /// Collect the media attached to <paramref name="messages"/> in rendering order (message order, then
        /// item order), skipping null items. The result pairs one-to-one with the markers produced by
        /// <see cref="GetContentWithMediaMarkers(string)"/> and is the list to pass to the engine's media
        /// generation overloads.
        /// </summary>
        /// <param name="messages">Messages. May be null, which yields an empty list.</param>
        /// <returns>Collected media. Never null; empty when no message carries media.</returns>
        public static List<MediaInput> CollectMedia(IEnumerable<ChatMessage> messages)
        {
            List<MediaInput> result = new List<MediaInput>();
            if (messages == null) return result;
            foreach (ChatMessage message in messages)
            {
                if (message == null || message.Media == null) continue;
                result.AddRange(message.Media.Where(m => m != null));
            }
            return result;
        }
    }
}