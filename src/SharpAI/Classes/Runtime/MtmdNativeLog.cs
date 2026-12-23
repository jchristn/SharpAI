namespace SharpAI.Classes.Runtime
{
    using System;
    using System.Runtime.InteropServices;
    using SyslogLogging;

    /// <summary>
    /// Routes the multimodal (mtmd) library's own log output, which LLamaSharp does not redirect, into the
    /// SharpAI log. Without this the library prints to the console, including debug lines that echo prompt
    /// text. Debug output is always discarded; warnings and errors are logged; informational output is
    /// logged only when native logging is enabled. Errors are also kept in <see cref="NativeErrorLog"/>.
    /// </summary>
    /// <remarks>Thread-safe; configuration happens once per process.</remarks>
    internal static class MtmdNativeLog
    {
        private const int LevelInfo = 2;
        private const int LevelWarn = 3;
        private const int LevelError = 4;
        private static readonly object _Lock = new object();
        private static bool _Configured = false;
        private static MtmdLogCallback _Callback = null;

        internal static void Configure(LoggingModule logging)
        {
            lock (_Lock)
            {
                if (_Configured) return;
                _Configured = true;
                try
                {
                    string mtmd = NativeLibraryLoader.MtmdPathFor(NativeLibraryLoader.ConfiguredLibraryPath);
                    if (mtmd == null || !NativeLibrary.TryLoad(mtmd, out IntPtr handle)) return;

                    bool forwardInfo = SharpAIEnvironment.GetBool(SharpAIEnvironment.EnableNativeLogging, false);
                    _Callback = (int level, IntPtr text, IntPtr userData) =>
                    {
                        if (level != LevelInfo && level != LevelWarn && level != LevelError) return;
                        string message = text == IntPtr.Zero ? null : Marshal.PtrToStringUTF8(text)?.TrimEnd('\r', '\n', ' ');
                        if (String.IsNullOrEmpty(message)) return;
                        if (level == LevelError)
                        {
                            NativeErrorLog.Record(message);
                            SharpAI.Logging.JsonLog.Warn(logging, "[mtmd] " + message);
                        }
                        else if (level == LevelWarn) SharpAI.Logging.JsonLog.Warn(logging, "[mtmd] " + message);
                        else if (forwardInfo) SharpAI.Logging.JsonLog.Info(logging, "[mtmd] " + message);
                    };

                    IntPtr callback = Marshal.GetFunctionPointerForDelegate(_Callback);
                    foreach (string export in new[] { "mtmd_log_set", "mtmd_helper_log_set" })
                    {
                        if (NativeLibrary.TryGetExport(handle, export, out IntPtr setter))
                            Marshal.GetDelegateForFunctionPointer<MtmdLogSetter>(setter)(callback, IntPtr.Zero);
                    }
                }
                catch (Exception ex)
                {
                    SharpAI.Logging.JsonLog.Debug(logging, "[MtmdNativeLog] could not redirect mtmd logging: " + ex.Message);
                }
            }
        }
    }
}
