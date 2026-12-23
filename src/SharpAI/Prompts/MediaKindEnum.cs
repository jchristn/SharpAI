namespace SharpAI.Prompts
{
    /// <summary>
    /// Kind of media attached to a chat message for a multimodal (MTMD) model.
    /// </summary>
    public enum MediaKindEnum
    {
        /// <summary>
        /// A still image such as PNG, JPEG, GIF, or BMP. Requires a projector that supports vision.
        /// </summary>
        Image,

        /// <summary>
        /// An audio clip such as WAV, MP3, or FLAC. Requires a projector that supports audio.
        /// </summary>
        Audio
    }
}
