using System.Net;
using System.Text;
using System.Text.Json.Nodes;

namespace AgentForge.TechnicalDebt;

internal static class SelfTest
{
    internal static async Task RunAsync()
    {
        using var handler = new MockGateway();
        using var client = new HttpClient(handler);
        var gateway = new ResponsesGateway(client, new Uri("https://example.invalid/openai/v1/responses"), "fixture-model", _ => Task.FromResult("test-token"));
        var result = await FixtureInvestigator.RunAsync(gateway, CancellationToken.None);
        if (result.EvidenceCount != 1 || result.Turns != 2 || handler.Calls != 3)
        {
            throw new InvalidOperationException("Expected one retry, one tool call and a verified citation.");
        }

        using var rejectedHandler = new MockGateway(reject: true);
        using var rejectedClient = new HttpClient(rejectedHandler);
        var rejectedGateway = new ResponsesGateway(rejectedClient, new Uri("https://example.invalid/openai/v1/responses"), "fixture-model",
            _ => Task.FromResult("test-token"));
        try
        {
            await FixtureInvestigator.RunAsync(rejectedGateway, CancellationToken.None);
        }
        catch (InvalidOperationException exception) when (exception.Message == "Missing or unsupported evidence citation.")
        {
            Console.WriteLine("Offline gateway contract checks passed.");
            return;
        }

        throw new InvalidOperationException("Unsupported evidence was accepted.");
    }

    private sealed class MockGateway(bool reject = false) : HttpMessageHandler
    {
        internal int Calls { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            var body = JsonNode.Parse(await request.Content!.ReadAsStringAsync(cancellationToken))!.AsObject();
            if (body["store"]?.GetValue<bool>() != false || body.ContainsKey("previous_response_id")
                || request.Headers.Authorization?.Parameter != "test-token")
            {
                throw new InvalidOperationException("Incorrect stateless request contract.");
            }

            if (Calls == 1 && !reject)
            {
                var retry = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
                retry.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.Zero);
                return retry;
            }

            if (Calls == 2 && !reject)
            {
                return Json("""
                    {"status":"completed","output":[{"type":"function_call","call_id":"c1","name":"read_fixture","arguments":"{}"}]}
                    """);
            }

            if (!reject && !body["input"]!.AsArray().Any(item => item?["type"]?.GetValue<string>() == "function_call_output"))
            {
                throw new InvalidOperationException("Tool output was not replayed.");
            }

            return Json("""
                {"status":"completed","output":[{"type":"message","content":[{"type":"output_text",
                "text":"{\"evidenceIds\":[\"E1\"],\"finding\":\"Potential non-atomic publication in synthetic example.\"}"}]}]}
                """);
        }

        private static HttpResponseMessage Json(string content) => new(HttpStatusCode.OK)
        {
            Content = new StringContent(content, Encoding.UTF8, "application/json")
        };
    }
}
