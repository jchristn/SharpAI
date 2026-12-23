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
            foreach (MediaInput item in media)
            {
                if (item == null) continue;
                if (item.Kind == MediaKindEnum.Image && !engine.SupportsVision)
                    throw new NotSupportedException("Model '" + model + "' does not accept images. Pull a vision model whose repository includes an mmproj projector file.");
                if (item.Kind == MediaKindEnum.Audio && !engine.SupportsAudio)
                    throw new NotSupportedException("Model '" + model + "' does not accept audio. Pull an audio-capable model whose repository includes an mmproj projector file.");
            }
        }
    }
}
