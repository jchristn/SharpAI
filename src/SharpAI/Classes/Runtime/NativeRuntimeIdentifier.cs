namespace SharpAI.Classes.Runtime
{
    using System;
    using System.IO;
    using System.Runtime.InteropServices;

    /// <summary>
    /// Resolves the LLamaSharp native runtime directory (RID) for the current process.
    /// Thread-safe; all members are stateless.
    /// </summary>
    internal static class NativeRuntimeIdentifier
    {
        /// <summary>Runtime identifiers that have packaged LLamaSharp native binaries.</summary>
        internal const string SupportedRuntimes = "win-x64, win-arm64, linux-x64, linux-arm64, linux-musl-x64, osx-x64, osx-arm64";

        /// <summary>
        /// Map an operating system, process architecture, and C library to a packaged runtime identifier.
        /// </summary>
        /// <param name="platform">Operating system.</param>
        /// <param name="architecture">Process architecture.</param>
        /// <param name="isMusl">True when the Linux host uses musl libc (for example, Alpine).</param>
        /// <returns>The runtime identifier, or null when no native binaries exist for the combination.</returns>
        internal static string Resolve(OSPlatform platform, Architecture architecture, bool isMusl)
        {
            if (architecture != Architecture.X64 && architecture != Architecture.Arm64) return null;
            string arch = architecture == Architecture.X64 ? "x64" : "arm64";

            if (platform == OSPlatform.Windows) return "win-" + arch;
            if (platform == OSPlatform.OSX) return "osx-" + arch;
            if (platform == OSPlatform.Linux)
            {
                if (!isMusl) return "linux-" + arch;
                return architecture == Architecture.X64 ? "linux-musl-x64" : null;
            }

            return null;
        }

        /// <summary>Resolve the runtime identifier for the current process.</summary>
        /// <returns>The runtime identifier.</returns>
        /// <exception cref="PlatformNotSupportedException">No native binaries exist for this operating system and architecture.</exception>
        internal static string GetCurrent()
        {
            OSPlatform platform = GetCurrentPlatform();
            bool isMusl = platform == OSPlatform.Linux && IsMusl();
            string rid = Resolve(platform, RuntimeInformation.ProcessArchitecture, isMusl);
            if (rid == null)
            {
                string os = RuntimeInformation.OSDescription + (isMusl ? " (musl)" : "");
                throw new PlatformNotSupportedException(
                    $"SharpAI native inference is not supported on {os} with process architecture {RuntimeInformation.ProcessArchitecture}. "
                    + $"Supported runtimes: {SupportedRuntimes}. Supply an explicit backend library path to use a custom build.");
            }

            return rid;
        }

        /// <summary>Determine whether the current Linux host uses musl libc.</summary>
        /// <returns>True for musl-based hosts such as Alpine.</returns>
        internal static bool IsMusl()
        {
            if (!OperatingSystem.IsLinux()) return false;
            if (RuntimeInformation.RuntimeIdentifier.Contains("-musl", StringComparison.OrdinalIgnoreCase)) return true;

            try
            {
                foreach (string directory in new[] { "/lib", "/usr/lib" })
                {
                    if (Directory.Exists(directory) && Directory.GetFiles(directory, "ld-musl-*.so.1").Length > 0) return true;
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }

            return false;
        }

        /// <summary>Determine whether the current process is an x64 process translated by Rosetta 2 on Apple Silicon.</summary>
        /// <returns>True when running under Rosetta 2.</returns>
        internal static bool IsRosettaTranslated()
        {
            if (!OperatingSystem.IsMacOS() || RuntimeInformation.ProcessArchitecture != Architecture.X64) return false;

            try
            {
                int translated = 0;
                IntPtr size = (IntPtr)sizeof(int);
                return sysctlbyname("sysctl.proc_translated", ref translated, ref size, IntPtr.Zero, IntPtr.Zero) == 0 && translated == 1;
            }
            catch (DllNotFoundException)
            {
                return false;
            }
            catch (EntryPointNotFoundException)
            {
                return false;
            }
        }

        private static OSPlatform GetCurrentPlatform()
        {
            if (OperatingSystem.IsWindows()) return OSPlatform.Windows;
            if (OperatingSystem.IsMacOS()) return OSPlatform.OSX;
            if (OperatingSystem.IsLinux()) return OSPlatform.Linux;
            return OSPlatform.Create("UNSUPPORTED");
        }

        [DllImport("libc", SetLastError = true)]
        private static extern int sysctlbyname(string name, ref int oldValue, ref IntPtr oldLength, IntPtr newValue, IntPtr newLength);
    }
}
