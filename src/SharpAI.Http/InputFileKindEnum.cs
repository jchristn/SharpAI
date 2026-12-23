namespace SharpAI.Http
{
    /// <summary>
    /// How a file can be given to a model.
    /// </summary>
    public enum InputFileKindEnum
    {
        /// <summary>
        /// An image, passed to a vision projector.
        /// </summary>
        Image,
        /// <summary>
        /// Audio, passed to an audio projector.
        /// </summary>
        Audio,
        /// <summary>
        /// UTF-8 text (plain text, JSON, CSV, Markdown, and similar), inlined into the prompt.
        /// </summary>
        Text,
        /// <summary>
        /// Anything else (for example PDF or Office documents); not usable as model input.
        /// </summary>
        Unsupported
    }
}
