namespace SharpAI.Operations
{
    using System;

    /// <summary>
    /// A progress report from <see cref="ModelPullService"/>, including the size of the complete model being pulled.
    /// Instances are created per report and are not shared between threads.
    /// </summary>
    public class ModelPullProgress
    {
        /// <summary>
        /// Local path of the file being written, or the model name for the final report. Never null.
        /// </summary>
        public string Path
        {
            get { return _Path; }
            set { _Path = value ?? throw new ArgumentNullException(nameof(Path)); }
        }

        /// <summary>
        /// Repository file name currently downloading, or null for the final report.
        /// </summary>
        public string FileName { get; set; } = null;

        /// <summary>
        /// Content digest of the file currently downloading as <c>sha256:&lt;lowercase hex&gt;</c>, from the upstream
        /// Hugging Face LFS object id, or null when unknown or for the final report.
        /// </summary>
        public string Digest { get; set; } = null;

        /// <summary>
        /// One-based position of the current file within the model's files. Minimum 1; default 1.
        /// </summary>
        public int FileIndex
        {
            get { return _FileIndex; }
            set { _FileIndex = value < 1 ? throw new ArgumentOutOfRangeException(nameof(FileIndex)) : value; }
        }

        /// <summary>
        /// Number of files making up the model; greater than 1 for split GGUF sets. Minimum 1; default 1.
        /// </summary>
        public int FileCount
        {
            get { return _FileCount; }
            set { _FileCount = value < 1 ? throw new ArgumentOutOfRangeException(nameof(FileCount)) : value; }
        }

        /// <summary>
        /// Bytes received so far across all files. Minimum 0.
        /// </summary>
        public long Downloaded
        {
            get { return _Downloaded; }
            set { _Downloaded = value < 0 ? throw new ArgumentOutOfRangeException(nameof(Downloaded)) : value; }
        }

        /// <summary>
        /// Total bytes of the complete model across all files. Minimum 0.
        /// </summary>
        public long Total
        {
            get { return _Total; }
            set { _Total = value < 0 ? throw new ArgumentOutOfRangeException(nameof(Total)) : value; }
        }

        /// <summary>
        /// Completed fraction from 0 to 1. Downloads report at most 0.99; 1 means the model is registered.
        /// </summary>
        public decimal Fraction
        {
            get { return _Fraction; }
            set { _Fraction = value < 0m || value > 1m ? throw new ArgumentOutOfRangeException(nameof(Fraction)) : value; }
        }

        private string _Path = String.Empty;
        private int _FileIndex = 1;
        private int _FileCount = 1;
        private long _Downloaded = 0;
        private long _Total = 0;
        private decimal _Fraction = 0m;

        /// <summary>
        /// Initializes an empty progress report.
        /// </summary>
        public ModelPullProgress()
        {
        }
    }
}
