namespace SharpAI.Serve
{
    using System;
    using SharpAI.Operations;
    using SyslogLogging;

    /// <summary>
    /// Reports download progress: a single rewritten line on an interactive terminal, otherwise a log entry every 10%.
    /// Thread safe.
    /// </summary>
    internal sealed class ServeDownloadProgress
    {
        private readonly LoggingModule _Logging;
        private readonly bool _Interactive;
        private readonly object _Lock = new object();
        private int _LastDecile = -1;
        private DateTime _LastDraw = DateTime.MinValue;
        private bool _Drawn;

        internal ServeDownloadProgress(LoggingModule logging, ServeOptions options)
        {
            _Logging = logging;
            _Interactive = !options.Quiet && options.LogFormat == "text" && !Console.IsErrorRedirected;
        }

        internal void Report(ModelPullProgress progress)
        {
            if (progress == null || progress.Total <= 0) return;
            lock (_Lock)
            {
                string files = progress.FileCount > 1 ? " file " + progress.FileIndex + "/" + progress.FileCount : "";
                string text = (progress.FileName ?? "model") + files + "  " + ServeModelDownloader.FormatBytes(progress.Downloaded) + " / "
                    + ServeModelDownloader.FormatBytes(progress.Total) + "  " + (progress.Fraction * 100m).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + "%";
                if (_Interactive)
                {
                    DateTime now = DateTime.UtcNow;
                    if (progress.Fraction < 1m && (now - _LastDraw).TotalMilliseconds < 200) return;
                    _LastDraw = now;
                    Console.Error.Write("\r  " + text.PadRight(78));
                    _Drawn = true;
                    return;
                }
                int decile = (int)Math.Floor(progress.Fraction * 10m);
                if (decile <= _LastDecile) return;
                _LastDecile = decile;
                _Logging.Log(Severity.Info, "download " + text);
            }
        }

        internal void Complete()
        {
            lock (_Lock)
            {
                if (_Drawn) Console.Error.WriteLine();
                _Drawn = false;
            }
        }
    }
}
