using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace AgentForge.TechnicalDebt;

internal sealed class ResponsesGateway(HttpClient http, Uri endpoint, string model, Func<CancellationToken, Task<string>> getToken)
{
    internal async Task<JsonObject> SendAsync(JsonArray history, JsonArray tools, CancellationToken cancellationToken)
    {
        if (endpoint.Scheme != Uri.UriSchemeHttps || endpoint.UserInfo.Length != 0 || endpoint.Fragment.Length != 0)
        {
            throw new InvalidOperationException("An HTTPS endpoint without embedded credentials or fragment is required.");
        }

        for (var attempt = 0; attempt < 3; attempt++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, endpoint);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await getToken(cancellationToken));
            request.Content = JsonContent.Create(new JsonObject
            {
                ["model"] = model,
                ["store"] = false,
                ["stream"] = false,
                ["input"] = history.DeepClone(),
                ["tools"] = tools.DeepClone(),
                ["include"] = new JsonArray(JsonValue.Create("reasoning.encrypted_content")),
                ["max_output_tokens"] = 1200
            });
            using var response = await http.SendAsync(request, cancellationToken);
            if (response.IsSuccessStatusCode)
            {
                await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
                return await JsonNode.ParseAsync(stream, cancellationToken: cancellationToken) as JsonObject
                    ?? throw new JsonException("Invalid gateway response.");
            }

            var retryable = response.StatusCode == HttpStatusCode.TooManyRequests || (int)response.StatusCode >= 500;
            if (!retryable || attempt == 2)
            {
                throw new HttpRequestException($"Gateway returned HTTP {(int)response.StatusCode}.", null, response.StatusCode);
            }

            var retry = response.Headers.RetryAfter;
            var delay = retry?.Delta ?? (retry?.Date is { } date ? date - DateTimeOffset.UtcNow : TimeSpan.FromSeconds(1 << attempt));
            if (delay > TimeSpan.FromSeconds(30))
            {
                throw new HttpRequestException("Gateway retry delay exceeds the investigation budget.", null, response.StatusCode);
            }

            await Task.Delay(delay < TimeSpan.Zero ? TimeSpan.Zero : delay, cancellationToken);
        }

        throw new InvalidOperationException("Retry budget exhausted.");
    }
}
