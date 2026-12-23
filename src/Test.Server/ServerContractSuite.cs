namespace Test.Server
{
    using System;
    using System.Collections.Generic;
    using System.Net.Http;
    using System.Threading;
    using System.Threading.Tasks;

    using Touchstone.Core;

    /// <summary>
    /// Live HTTP contract suite for a running SharpAI server. These assert the API shapes and error
    /// envelopes over the wire (no model required), formalizing the manual live smoke into a repeatable,
    /// CI-runnable check. The client must carry an administrator bearer token, and the server must already be
    /// running at the supplied base URL with both <c>Telemetry.Enable</c> and
    /// <c>Rest.Telemetry.Enable</c> set to false (the suite asserts <c>/metrics</c> → 404, the telemetry-disabled no-op).
    /// </summary>
    public static class ServerContractSuite
    {
        /// <summary>
        /// Build the server contract suite bound to a base URL.
        /// </summary>
        /// <param name="client">HTTP client.</param>
        /// <param name="baseUrl">Server base URL (for example http://127.0.0.1:8000).</param>
        /// <returns>Suite descriptor.</returns>
        public static TestSuiteDescriptor Build(HttpClient client, string baseUrl)
        {
            string root = baseUrl.TrimEnd('/');

            List<TestCaseDescriptor> cases = new List<TestCaseDescriptor>
            {
                new TestCaseDescriptor("Server", "Health", "GET /health is a healthy liveness probe",
                    async ct =>
                    {
                        HttpResponseMessage r = await client.GetAsync(root + "/health", ct).ConfigureAwait(false);
                        Assert.Status(r, 200);
                        Assert.Contains(await Body(r), "healthy");
                    }),

                new TestCaseDescriptor("Server", "Ready", "GET /ready reports readiness with per-check detail",
                    async ct =>
                    {
                        HttpResponseMessage r = await client.GetAsync(root + "/ready", ct).ConfigureAwait(false);
                        Assert.True((int)r.StatusCode == 200 || (int)r.StatusCode == 503, "ready returns 200 or 503");
                        string body = await Body(r);
                        Assert.Contains(body, "database_initialized");
                        Assert.Contains(body, "telemetry_ready");
                    }),

                new TestCaseDescriptor("Server", "Version", "GET /api/version returns the server version",
                    async ct =>
                    {
                        HttpResponseMessage r = await client.GetAsync(root + "/api/version", ct).ConfigureAwait(false);
                        Assert.Status(r, 200);
                        Assert.Contains(await Body(r), "version");
                    }),

                new TestCaseDescriptor("Server", "OpenAI_Models_Shape", "GET /v1/models returns the OpenAI list shape",
                    async ct =>
                    {
                        HttpResponseMessage r = await client.GetAsync(root + "/v1/models", ct).ConfigureAwait(false);
                        Assert.Status(r, 200);
                        string body = await Body(r);
                        Assert.Contains(body, "\"object\":\"list\"");
                        Assert.Contains(body, "\"data\"");
                    }),

                new TestCaseDescriptor("Server", "Ollama_Tags_Shape", "GET /api/tags returns the Ollama models shape",
                    async ct =>
                    {
                        HttpResponseMessage r = await client.GetAsync(root + "/api/tags", ct).ConfigureAwait(false);
                        Assert.Status(r, 200);
                        Assert.Contains(await Body(r), "\"models\"");
                    }),

                new TestCaseDescriptor("Server", "OpenAI_Model_Missing", "GET /v1/models/{id} returns the OpenAI model_not_found envelope, including slash names",
                    async ct =>
                    {
                        foreach (string path in new[] { "/v1/models/sharpai-contract-missing", "/v1/models/owner%2Fsharpai-contract-missing", "/v1/models/owner/sharpai-contract-missing" })
                        {
                            HttpResponseMessage r = await client.GetAsync(root + path, ct).ConfigureAwait(false);
                            Assert.Status(r, 404);
                            string body = await Body(r);
                            Assert.Contains(body, "\"code\":\"model_not_found\"");
                            Assert.Contains(body, "\"param\":\"model\"");
                        }
                    }),

                new TestCaseDescriptor("Server", "Ollama_Delete_Requires_Name", "DELETE /api/delete without a model name is 400, and 'model' or 'name' bind",
                    async ct =>
                    {
                        Assert.Status(await Send(client, HttpMethod.Delete, root + "/api/delete", "{}", ct).ConfigureAwait(false), 400);
                        Assert.Status(await Send(client, HttpMethod.Delete, root + "/api/delete", "{\"model\":\"sharpai-contract-missing\"}", ct).ConfigureAwait(false), 404);
                        Assert.Status(await Send(client, HttpMethod.Delete, root + "/api/delete", "{\"name\":\"sharpai-contract-missing\"}", ct).ConfigureAwait(false), 404);
                    }),

                new TestCaseDescriptor("Server", "Ollama_KeepAlive_Binding", "keep_alive accepts numbers and durations; malformed values are 400",
                    async ct =>
                    {
                        // A missing model returns 404 only after keep_alive binds, so 404 proves the value was accepted.
                        foreach (string value in new[] { "0", "-1", "300", "\"5m\"", "\"1h30m\"" })
                            Assert.Status(await Send(client, HttpMethod.Post, root + "/api/generate", "{\"model\":\"sharpai-contract-missing\",\"prompt\":\"x\",\"stream\":false,\"keep_alive\":" + value + "}", ct).ConfigureAwait(false), 404);
                        Assert.Status(await Send(client, HttpMethod.Post, root + "/api/generate", "{\"model\":\"sharpai-contract-missing\",\"prompt\":\"x\",\"keep_alive\":\"soon\"}", ct).ConfigureAwait(false), 400);
                    }),

                new TestCaseDescriptor("Server", "OpenApi_Document", "GET /openapi.json serves the OpenAPI document",
                    async ct =>
                    {
                        HttpResponseMessage r = await client.GetAsync(root + "/openapi.json", ct).ConfigureAwait(false);
                        Assert.Status(r, 200);
                        Assert.Contains(await Body(r), "\"openapi\"");
                    }),

                new TestCaseDescriptor("Server", "Metrics_Disabled", "GET /metrics is 404 when telemetry is disabled (clean no-op)",
                    async ct =>
                    {
                        HttpResponseMessage r = await client.GetAsync(root + "/metrics", ct).ConfigureAwait(false);
                        Assert.Status(r, 404);
                    }),

                new TestCaseDescriptor("Server", "RequestHistory_Envelope", "GET /v1.0/api/request-history returns an enumeration envelope",
                    async ct =>
                    {
                        HttpResponseMessage r = await client.GetAsync(root + "/v1.0/api/request-history?pageSize=1", ct).ConfigureAwait(false);
                        Assert.Status(r, 200);
                        string body = await Body(r);
                        Assert.True(body.Contains("Objects") || body.Contains("objects"), "response has an Objects collection");
                    }),

                new TestCaseDescriptor("Server", "OpenAI_Error_Envelope", "A missing model yields the OpenAI error envelope (W4.T7)",
                    async ct =>
                    {
                        StringContent payload = new StringContent(
                            "{\"model\":\"does-not-exist-xyz\",\"messages\":[{\"role\":\"user\",\"content\":\"hi\"}]}",
                            System.Text.Encoding.UTF8, "application/json");
                        HttpResponseMessage r = await client.PostAsync(root + "/v1/chat/completions", payload, ct).ConfigureAwait(false);
                        Assert.True((int)r.StatusCode >= 400, "missing model is an error status");
                        string body = await Body(r);
                        Assert.Contains(body, "\"error\"");
                        Assert.Contains(body, "\"type\"");
                    }),

                new TestCaseDescriptor("Server", "Ollama_Error_Shape", "A missing model yields the Ollama error shape",
                    async ct =>
                    {
                        StringContent payload = new StringContent(
                            "{\"model\":\"does-not-exist-xyz\",\"prompt\":\"hi\"}",
                            System.Text.Encoding.UTF8, "application/json");
                        HttpResponseMessage r = await client.PostAsync(root + "/api/generate", payload, ct).ConfigureAwait(false);
                        Assert.True((int)r.StatusCode >= 400, "missing model is an error status");
                        Assert.Contains(await Body(r), "\"error\"");
                    })
            };

            return new TestSuiteDescriptor("Server", "Live server HTTP contracts", cases, null, null);
        }

        private static async Task<string> Body(HttpResponseMessage response)
        {
            return await response.Content.ReadAsStringAsync().ConfigureAwait(false);
        }

        private static async Task<HttpResponseMessage> Send(HttpClient client, HttpMethod method, string url, string json, CancellationToken ct)
        {
            using HttpRequestMessage request = new HttpRequestMessage(method, url)
            {
                Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json")
            };
            return await client.SendAsync(request, ct).ConfigureAwait(false);
        }
    }
}
