namespace Test.Xunit
{
    using System;
    using System.Net;
    using System.Net.Http;
    using System.Net.Sockets;
    using System.Text.Json;
    using System.Threading.Tasks;
    using SharpAI.Http;
    using SharpAI.Models;
    using WatsonWebserver;
    using WatsonWebserver.Core;
    using Xunit;

    /// <summary>GET /v1/models/{id} over a real Watson listener, including slash-containing names.</summary>
    public sealed class OpenAIModelRouteTests : IDisposable
    {
        private readonly Webserver _Server;
        private readonly HttpClient _Client = new HttpClient();
        private readonly string _Root;

        public OpenAIModelRouteTests()
        {
            int port = FreePort();
            _Root = "http://127.0.0.1:" + port;
            _Server = new Webserver(new WebserverSettings { Hostname = "127.0.0.1", Port = port }, async context =>
            {
                context.Response.StatusCode = 404;
                await context.Response.Send("no route");
            });
            _Server.Get("/v1/models", request => Task.FromResult<object>(new { @object = "list" }));
            foreach (string route in new[] { OpenAIModelRoutes.ModelRoute, OpenAIModelRoutes.OwnedModelRoute })
            {
                _Server.Get(route, request =>
                {
                    string? id = OpenAIModelRoutes.GetModelId(request);
                    ModelFile? model = Find(id);
                    return Task.FromResult<object>(model == null ? OpenAIModelRoutes.NotFound(request, id) : OpenAIModelRoutes.ToModelObject(model));
                });
            }
            _Server.Start();
        }

        public void Dispose()
        {
            _Server.Stop();
            _Server.Dispose();
            _Client.Dispose();
        }

        private static int FreePort()
        {
            TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            listener.Stop();
            return port;
        }

        private static ModelFile? Find(string? id)
        {
            foreach (string name in new[] { "plain-model", "unsloth/Qwen3-GGUF", "owner/model:Q4_K_M" })
                if (String.Equals(id, name, StringComparison.Ordinal))
                    return new ModelFile { Name = name, CreatedUtc = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc) };
            return null;
        }

        [Theory]
        [InlineData("/v1/models/plain-model", "plain-model")]
        [InlineData("/v1/models/unsloth%2FQwen3-GGUF", "unsloth/Qwen3-GGUF")]
        [InlineData("/v1/models/unsloth%2fQwen3-GGUF", "unsloth/Qwen3-GGUF")]
        [InlineData("/v1/models/unsloth/Qwen3-GGUF", "unsloth/Qwen3-GGUF")]
        [InlineData("/v1/models/owner/model%3AQ4_K_M", "owner/model:Q4_K_M")]
        [InlineData("/v1/models/owner/model:Q4_K_M", "owner/model:Q4_K_M")]
        public async Task FoundReturnsOpenAIModelObject(string path, string id)
        {
            using HttpResponseMessage response = await _Client.GetAsync(_Root + path);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using JsonDocument document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.Equal(id, document.RootElement.GetProperty("id").GetString());
            Assert.Equal("model", document.RootElement.GetProperty("object").GetString());
            Assert.Equal(1767225600, document.RootElement.GetProperty("created").GetInt64());
            Assert.Equal("sharpai", document.RootElement.GetProperty("owned_by").GetString());
        }

        [Theory]
        [InlineData("/v1/models/missing", "missing")]
        [InlineData("/v1/models/unsloth%2FMissing", "unsloth/Missing")]
        [InlineData("/v1/models/unsloth/Missing", "unsloth/Missing")]
        public async Task MissingReturnsOpenAIErrorEnvelope(string path, string id)
        {
            using HttpResponseMessage response = await _Client.GetAsync(_Root + path);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            using JsonDocument document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            JsonElement error = document.RootElement.GetProperty("error");
            Assert.Equal("invalid_request_error", error.GetProperty("type").GetString());
            Assert.Equal("model", error.GetProperty("param").GetString());
            Assert.Equal("model_not_found", error.GetProperty("code").GetString());
            Assert.Contains(id, error.GetProperty("message").GetString());
        }

        [Fact]
        public async Task ListRouteIsUnaffected()
        {
            using HttpResponseMessage response = await _Client.GetAsync(_Root + "/v1/models");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Contains("list", await response.Content.ReadAsStringAsync());
        }
    }
}
