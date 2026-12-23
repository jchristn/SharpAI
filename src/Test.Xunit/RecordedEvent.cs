namespace Test.Xunit
{
    using System;
    using System.Text.Json.Nodes;

    /// <summary>One Responses streaming event captured by a test sink.</summary>
    internal sealed class RecordedEvent
    {
        /// <summary>Event type.</summary>
        public string Type { get; set; } = String.Empty;

        /// <summary>Event payload.</summary>
        public JsonObject Data { get; set; } = new JsonObject();
    }
}
