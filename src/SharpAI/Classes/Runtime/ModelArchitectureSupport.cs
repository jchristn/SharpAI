namespace SharpAI.Classes.Runtime
{
    using System;
    using System.Collections.Concurrent;
    using System.Collections.Generic;
    using System.IO;
    using System.Text;
    using System.Text.RegularExpressions;

    /// <summary>
    /// Answers whether the loaded native library (llama.cpp's <c>libllama</c>) supports a GGUF architecture, without
    /// loading the model. llama.cpp compiles its architecture names into the library as NUL-terminated strings, so a
    /// name absent from the library cannot load. Architectures that failed to load are also remembered. Thread safe.
    /// </summary>
    public static class ModelArchitectureSupport
    {
        private static readonly Regex _UnknownArchitecture = new Regex(@"unknown model architecture:\s*'([^']+)'", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly ConcurrentDictionary<string, bool> _Known = new ConcurrentDictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        private static readonly object _Lock = new object();
        private static string _LibraryPath = null;
        private static byte[] _Library = null;

        /// <summary>
        /// Path of the native <c>libllama</c> library in use, set when the backend is configured. Null before then.
        /// Setting a different path clears cached answers.
        /// </summary>
        public static string LibraryPath
        {
            get { return _LibraryPath; }
            set
            {
                lock (_Lock)
                {
                    if (String.Equals(_LibraryPath, value, StringComparison.Ordinal)) return;
                    _LibraryPath = value;
                    _Library = null;
                    _Known.Clear();
                }
            }
        }

        /// <summary>
        /// Whether an architecture is supported: true or false when known, null when it cannot be determined (no
        /// library configured or readable, or an empty name).
        /// </summary>
        /// <param name="architecture">GGUF <c>general.architecture</c> value.</param>
        /// <returns>True, false, or null when unknown.</returns>
        public static bool? IsSupported(string architecture)
        {
            if (String.IsNullOrWhiteSpace(architecture)) return null;
            if (_Known.TryGetValue(architecture, out bool known)) return known;
            byte[] library = ReadLibrary();
            if (library == null) return null;
            bool found = Contains(library, Encoding.ASCII.GetBytes("\0" + architecture + "\0"));
            _Known[architecture] = found;
            return found;
        }

        /// <summary>
        /// Remember an architecture the native library rejected, so later checks answer false without scanning.
        /// </summary>
        /// <param name="architecture">Architecture name; ignored when empty.</param>
        public static void RecordUnsupported(string architecture)
        {
            if (String.IsNullOrWhiteSpace(architecture)) return;
            _Known[architecture] = false;
        }

        /// <summary>
        /// Find the architecture named in native load errors such as <c>unknown model architecture: 'qwen4exp'</c>.
        /// </summary>
        /// <param name="messages">Native error messages; null returns null.</param>
        /// <returns>The architecture, or null when no message names one.</returns>
        public static string FindUnknownArchitecture(IEnumerable<string> messages)
        {
            if (messages == null) return null;
            foreach (string message in messages)
            {
                if (String.IsNullOrEmpty(message)) continue;
                Match match = _UnknownArchitecture.Match(message);
                if (match.Success) return match.Groups[1].Value;
            }
            return null;
        }

        /// <summary>
        /// Message explaining that an architecture is not supported by this build, with what to do about it.
        /// </summary>
        /// <param name="architecture">Architecture name.</param>
        /// <param name="modelName">Model name or file name; may be null.</param>
        /// <returns>The message.</returns>
        public static string UnsupportedMessage(string architecture, string modelName)
        {
            string subject = String.IsNullOrEmpty(modelName) ? "This model" : "Model '" + modelName + "'";
#if NET10_0_OR_GREATER
            const string remedy = "Use a model with a supported architecture, or upgrade SharpAI to a release with a newer LLamaSharp.";
#else
            // The .NET 8 build stays on an older LLamaSharp because newer releases require .NET 11 libraries.
            const string remedy = "Use a model with a supported architecture, run SharpAI on .NET 10 (which uses a newer LLamaSharp), "
                + "or upgrade SharpAI to a release with a newer LLamaSharp.";
#endif
            return subject + " uses the '" + architecture + "' architecture, which this SharpAI build cannot run: its llama.cpp "
                + "(LLamaSharp " + NativeBackendInfo.LlamaSharpVersion + ") does not include that architecture. " + remedy;
        }

        private static byte[] ReadLibrary()
        {
            lock (_Lock)
            {
                if (_Library != null) return _Library;
                if (String.IsNullOrEmpty(_LibraryPath) || !File.Exists(_LibraryPath)) return null;
                try { _Library = File.ReadAllBytes(_LibraryPath); }
                catch (IOException) { return null; }
                catch (UnauthorizedAccessException) { return null; }
                return _Library;
            }
        }

        private static bool Contains(byte[] data, byte[] pattern)
        {
            return data.AsSpan().IndexOf(pattern) >= 0;
        }
    }
}
