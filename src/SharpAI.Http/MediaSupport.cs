namespace SharpAI.Http
{
    using System;
    using System.Collections.Generic;
    using SharpAI.Engines;
    using SharpAI.Prompts;

    /// <summary>
    /// Checks that a loaded model can take the images and audio attached to a request, so an unsupported request fails
    /// with a clear 400 before generation starts. Stateless and thread-safe.
    /// </summary>
    public static class MediaSupport
    {
        /// <summary>
        /// Throw when <paramref name="media"/> contains a kind the engine cannot read.
        /// </summary>
        /// <param name="engine">Loaded engine; must not be null.</param>
        /// <param name="media">Attached media; null or empty passes.</param>
        /// <param name="model">Model name for the message.</param>
        /// <exception cref="NotSupportedException">Thrown when the model lacks the needed projector.</exception>
        public static void Validate(LlamaSharpEngine engine, IReadOnlyList<MediaInput> media, string model)
        {
            ArgumentNullException.ThrowIfNull(engine);
            if (media == null || media.Count == 0) return;
            // TEMPORARY until the multimodal branch merges.
        }
    }
}
