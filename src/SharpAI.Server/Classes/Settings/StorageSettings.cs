namespace SharpAI.Server.Classes.Settings
{
    using System;

    /// <summary>
    /// Storage settings.
    /// </summary>
    public class StorageSettings
    {
        /// <summary>
        /// Temporary storage directory.
        /// </summary>
        public string TempDirectory
        {
            get
            {
                return _TempDirectory;
            }
            set
            {
                if (!String.IsNullOrEmpty(value)) value = NormalizeDirectory(value);
                _TempDirectory = value;
            }
        }

        /// <summary>
        /// Models directory.
        /// </summary>
        public string ModelsDirectory
        {
            get
            {
                return _ModelsDirectory;
            }
            set
            {
                if (!String.IsNullOrEmpty(value)) value = NormalizeDirectory(value);
                _ModelsDirectory = value;
            }
        }

        /// <summary>
        /// Directory for files uploaded through <c>/v1/files</c>; each tenant gets a subdirectory. Default <c>./files/</c>.
        /// </summary>
        public string FilesDirectory
        {
            get
            {
                return _FilesDirectory;
            }
            set
            {
                if (!String.IsNullOrEmpty(value)) value = NormalizeDirectory(value);
                _FilesDirectory = String.IsNullOrEmpty(value) ? "./files/" : value;
            }
        }

        /// <summary>
        /// Largest file accepted by <c>/v1/files</c>, in bytes. Minimum 1; maximum 2147483647 (2 GiB);
        /// default 104857600 (100 MiB). Audio uploads to <c>/v1/audio/*</c> are limited to 25 MiB independently.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when outside 1 to 2147483647.</exception>
        public long MaxUploadBytes
        {
            get
            {
                return _MaxUploadBytes;
            }
            set
            {
                if (value < 1 || value > Int32.MaxValue) throw new ArgumentOutOfRangeException(nameof(MaxUploadBytes), "MaxUploadBytes must be between 1 and 2147483647.");
                _MaxUploadBytes = value;
            }
        }

        private string _TempDirectory = "./temp/";
        private string _ModelsDirectory = "./models/";
        private string _FilesDirectory = "./files/";
        private long _MaxUploadBytes = 104857600;

        /// <summary>
        /// Instantiate.
        /// </summary>
        public StorageSettings()
        {

        }

        /// <summary>
        /// Normalize directory path.
        /// </summary>
        /// <param name="directory">Directory.</param>
        /// <returns>Normalized directory.</returns>
        public static string NormalizeDirectory(string directory)
        {
            directory = directory.Replace("\\", "/");
            if (!directory.EndsWith("/")) directory += "/";
            return directory;
        }
    }
}