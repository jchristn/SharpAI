namespace Test.Server
{
    using System;
    using System.Net.Http;
    using System.Text.Json;
    using System.Threading;
    using System.Threading.Tasks;

    /// <summary>
    /// Signs in to a live server as the seeded administrator. SHARPAI_TEST_ADMIN_EMAIL and
    /// SHARPAI_TEST_ADMIN_PASSWORD override the initial credentials. Thread-safe; holds no state.
    /// </summary>
    public static class AdministratorSession
    {
        /// <summary>
        /// Exchange administrator credentials for a bearer session token.
        /// </summary>
        /// <param name="client">HTTP client.</param>
        /// <param name="root">Server base URL without a trailing slash.</param>
        /// <param name="ct">Cancellation token.</param>
        /// <returns>Session token; never null or empty.</returns>
        /// <exception cref="InvalidOperationException">The server rejected the credentials or returned no token.</exception>
        public static async Task<string> SignInAsync(HttpClient client, string root, CancellationToken ct = default)
        {
            ArgumentNullException.ThrowIfNull(client);
            ArgumentException.ThrowIfNullOrEmpty(root);

            using HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Post, root + "/v1.0/token");
            request.Headers.Add("x-email", Environment.GetEnvironmentVariable("SHARPAI_TEST_ADMIN_EMAIL") ?? "admin@sharpai");
            request.Headers.Add("x-password", Environment.GetEnvironmentVariable("SHARPAI_TEST_ADMIN_PASSWORD") ?? "password");
            request.Headers.Add("x-tenant-guid", "default");

            using HttpResponseMessage response = await client.SendAsync(request, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                throw new InvalidOperationException("Administrator sign-in failed with HTTP " + (int)response.StatusCode + ".");

            using JsonDocument document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
            string? token = document.RootElement.TryGetProperty("token", out JsonElement value) ? value.GetString() : null;
            if (String.IsNullOrEmpty(token)) throw new InvalidOperationException("Administrator sign-in returned no token.");
            return token;
        }
    }
}
