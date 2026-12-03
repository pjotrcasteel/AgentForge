using Azure.Core;
using Azure.Identity;
using AgentForge.TechnicalDebt;

if (args is ["--self-test"])
{
    await SelfTest.RunAsync();
    return;
}

if (args is not ["--investigate-fixture"])
{
    throw new InvalidOperationException("Explicit mode required: --self-test or --investigate-fixture.");
}

string Required(string name) => Environment.GetEnvironmentVariable(name) is { Length: > 0 } value
    ? value
    : throw new InvalidOperationException($"Missing configuration: {name}.");

var endpoint = new Uri(Required("DEBT_RESPONSES_URL"), UriKind.Absolute);
var scope = Required("DEBT_TOKEN_SCOPE");
var credential = new ManagedIdentityCredential(ManagedIdentityId.FromUserAssignedClientId(Required("DEBT_IDENTITY_CLIENT_ID")));
using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(60) };
using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(3));
var gateway = new ResponsesGateway(http, endpoint, Required("DEBT_MODEL"), async ct =>
{
    var token = await credential.GetTokenAsync(new TokenRequestContext([scope]), ct);
    return token.Token;
});

var result = await FixtureInvestigator.RunAsync(gateway, deadline.Token);
// Synthetic fixture only. Do not emit proprietary source or arbitrary model text into cloud logs.
Console.WriteLine($"Fixture investigation completed. Evidence count: {result.EvidenceCount}; model turns: {result.Turns}.");
