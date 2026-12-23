namespace SharpAI.Http
{
    /// <summary>
    /// How a chat response treats the model's reasoning (<c>&lt;think&gt;</c> blocks).
    /// </summary>
    public enum ReasoningModeEnum
    {
        /// <summary>
        /// Return reasoning separately from the answer (Ollama <c>thinking</c>, OpenAI <c>reasoning_content</c>).
        /// </summary>
        Split,
        /// <summary>
        /// Keep reasoning out of the answer and do not return it.
        /// </summary>
        Suppress,
        /// <summary>
        /// Leave reasoning inline in the answer text, as the model produced it.
        /// </summary>
        Raw
    }
}
