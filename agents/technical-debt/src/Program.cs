using Azure.Core;
using Azure.Identity;
using Azure.Storage.Blobs;
using AgentForge.TechnicalDebt;

if (args is ["--self-test"])
{
    await SelfTest.RunAsync();
    await DurableSelfTest.RunAsync();
    return;
}

if (args is ["--storage-self-test"])
{
    await DurableSelfTest.RunStorageAsync(new BlobContainerClient("UseDevelopmentStorage=true", $"fixture-tasks-{Guid.NewGuid():N}",
        new BlobClientOptions(BlobClientOptions.ServiceVersion.V2023_11_03)));
    return;
}

if (args is not ["--investigate-fixture"] and not ["--api"] and not ["--run-next"])
{
    throw new InvalidOperationException("Explicit mode required.");
}

var credential = new ManagedIdentityCredential(ManagedIdentityId.FromUserAssignedClientId(Required("DEBT_IDENTITY_CLIENT_ID")));

if (args is ["--api"] or ["--run-next"])
{
    var uri = new Uri(Required("DEBT_TASK_CONTAINER_URL"), UriKind.Absolute);
    if (uri.Scheme != Uri.UriSchemeHttps || uri.UserInfo.Length != 0 || uri.Query.Length != 0 || uri.Fragment.Length != 0)
    {
        throw new InvalidOperationException("An HTTPS blob container URL without credentials is required.");
    }

    var ledger = new TaskLedger(new BlobTaskStore(new BlobContainerClient(uri, credential)), TimeProvider.System);
    if (args is ["--api"])
    {
        await TaskApi.RunAsync(ledger, Required("DEBT_TENANT_ID"), Required("DEBT_API_AUDIENCE"));
        return;
    }

    using var client = CreateHttpClient();
    var workerGateway = CreateGateway(client, credential);
    await ledger.RunNextAsync(ct => FixtureInvestigator.RunAsync(workerGateway, ct), CancellationToken.None);
    return;
}

using var http = CreateHttpClient();
using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(3));
var gateway = CreateGateway(http, credential);
var result = await FixtureInvestigator.RunAsync(gateway, deadline.Token);
Console.WriteLine($"Fixture investigation completed. Evidence count: {result.EvidenceCount}; model turns: {result.Turns}.");

static string Required(string name) => Environment.GetEnvironmentVariable(name) is { Length: > 0 } value
    ? value
    : throw new InvalidOperationException($"Missing configuration: {name}.");

static HttpClient CreateHttpClient() => new(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(60) };

static ResponsesGateway CreateGateway(HttpClient http, TokenCredential credential)
{
    var endpoint = new Uri(Required("DEBT_RESPONSES_URL"), UriKind.Absolute);
    var scope = Required("DEBT_TOKEN_SCOPE");
    return new ResponsesGateway(http, endpoint, Required("DEBT_MODEL"), async ct =>
    {
        var token = await credential.GetTokenAsync(new TokenRequestContext([scope]), ct);
        return token.Token;
    });
}
