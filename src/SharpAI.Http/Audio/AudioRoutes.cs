namespace SharpAI.Http.Audio
{
    /// <summary>
    /// Route paths of the audio API. Thread-safe; all members are constant.
    /// </summary>
    public static class AudioRoutes
    {
        /// <summary><c>POST</c>: speech to text in the spoken language.</summary>
        public const string Transcriptions = "/v1/audio/transcriptions";

        /// <summary><c>POST</c>: speech to English text.</summary>
        public const string Translations = "/v1/audio/translations";
    }
}
