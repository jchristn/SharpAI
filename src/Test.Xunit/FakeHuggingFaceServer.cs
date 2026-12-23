namespace Test.Xunit
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Net;
    using System.Net.Sockets;
    using System.Security.Cryptography;
    using System.Text;
    using System.Text.Json;
    using System.Threading.Tasks;

    /// <summary>Loopback stand-in for the Hugging Face metadata, tree, and resolve endpoints of one repository.</summary>
    internal sealed class FakeHuggingFaceServer : IDisposable
    {
        internal const string Revision = "0123456789abcdef0123456789abcdef01234567";
        private readonly HttpListener _Listener = new HttpListener();
        private readonly Dictionary<string, byte[]> _Files;
        private readonly string _Repository;
        private readonly List<string> _Downloads = new List<string>();
        private readonly object _Lock = new object();

        internal FakeHuggingFaceServer(string repository, Dictionary<string, byte[]> files)
        {
            _Repository = repository;
            _Files = files;
            TcpListener probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            int port = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();
            BaseUrl = "http://127.0.0.1:" + port;
            _Listener.Prefixes.Add(BaseUrl + "/");
            _Listener.Start();
            _ = Task.Run(ServeAsync);
        }

        internal string BaseUrl { get; }

        internal List<string> Downloads { get { lock (_Lock) { return _Downloads.ToList(); } } }

        public void Dispose()
        {
            try { _Listener.Stop(); } catch (ObjectDisposedException) { }
            _Listener.Close();
        }

        private async Task ServeAsync()
        {
            while (_Listener.IsListening)
            {
                HttpListenerContext context;
                try { context = await _Listener.GetContextAsync().ConfigureAwait(false); }
                catch (HttpListenerException) { return; }
                catch (ObjectDisposedException) { return; }
                try { Handle(context); }
                finally { context.Response.Close(); }
            }
        }

        private void Handle(HttpListenerContext context)
        {
            string path = Uri.UnescapeDataString(context.Request.Url!.AbsolutePath);
            string api = "/api/models/" + _Repository;
            string resolve = "/" + _Repository + "/resolve/" + Revision + "/";
            byte[] body;
            if (path.StartsWith(api + "/tree/", StringComparison.Ordinal))
            {
                body = JsonSerializer.SerializeToUtf8Bytes(_Files.Select(f => new Dictionary<string, object>
                {
                    { "type", "file" }, { "path", f.Key }, { "size", f.Value.Length },
                    { "lfs", Convert.ToHexString(SHA256.HashData(f.Value)).ToLowerInvariant() }
                }).ToArray());
            }
            else if (path == api || path.StartsWith(api + "/revision/", StringComparison.Ordinal))
            {
                body = Encoding.UTF8.GetBytes("{\"id\":\"" + _Repository + "\",\"sha\":\"" + Revision + "\"}");
            }
            else if (path.StartsWith(resolve, StringComparison.Ordinal) && _Files.TryGetValue(path.Substring(resolve.Length), out byte[]? file))
            {
                lock (_Lock) { _Downloads.Add(path.Substring(resolve.Length)); }
                body = file;
            }
            else
            {
                context.Response.StatusCode = 404;
                return;
            }

            context.Response.StatusCode = 200;
            context.Response.ContentLength64 = body.Length;
            context.Response.OutputStream.Write(body, 0, body.Length);
        }
    }
}
