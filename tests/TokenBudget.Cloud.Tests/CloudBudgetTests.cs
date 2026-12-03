using System.Net;
using System.Text;
using System.Text.Json;
using Azure.Core;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TokenBudget.Application;
using TokenBudget.Billing;
using TokenBudget.Cloud.Gateway;
using TokenBudget.Cloud.Persistence;
using TokenBudget.Domain;

namespace TokenBudget.Cloud.Tests;

[TestClass]
public sealed class CloudBudgetTests
{
    private static readonly GatewayOptions Options = new(new Uri("https://gateway.example.invalid/v1/responses"),
        "api://gateway.example.invalid/.default", "66666666-6666-6666-6666-666666666666", "approved-model");

    private static readonly CloudCaller Caller = new(Guid.Parse("11111111-1111-1111-1111-111111111111"),
        Guid.Parse("22222222-2222-2222-2222-222222222222"));

    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public async Task GatewayUsesManagedCredentialScopeAndStatelessRequest()
    {
        const string body = """
            {"status":"completed","output":[{"type":"reasoning"},{"type":"message","role":"assistant",
            "content":[{"type":"output_text","text":"Bound the task."}]}],
            "usage":{"input_tokens":100,"output_tokens":30,"total_tokens":130,
            "input_tokens_details":{"cached_tokens":20},"output_tokens_details":{"reasoning_tokens":10}}}
            """;
        using var handler = new GatewayHandler(HttpStatusCode.OK, body);
        using var client = new HttpClient(handler);
        var credential = new FakeCredential();
        GatewayReview result = await new ResponsesGatewayReviewer(client, credential, Options)
            .ReviewAsync("synthetic evidence", TestContext.CancellationToken);

        Assert.AreEqual(Options.Scope, credential.Scope);
        Assert.AreEqual("Bearer fixture-token", handler.Authorization);
        Assert.AreEqual(Options.Endpoint, handler.Endpoint);
        Assert.AreEqual(1, handler.Calls);
        using JsonDocument json = JsonDocument.Parse(handler.Body!);
        JsonElement request = json.RootElement;
        Assert.AreEqual("approved-model", request.GetProperty("model").GetString());
        Assert.IsFalse(request.GetProperty("store").GetBoolean());
        Assert.IsFalse(request.GetProperty("stream").GetBoolean());
        Assert.IsFalse(request.GetProperty("background").GetBoolean());
        Assert.IsFalse(request.TryGetProperty("previous_response_id", out _));
        Assert.IsFalse(request.TryGetProperty("conversation", out _));
        Assert.IsFalse(request.TryGetProperty("tools", out _));
        Assert.AreEqual(800, request.GetProperty("max_output_tokens").GetInt32());
        Assert.AreEqual("Completed", result.Status);
        Assert.AreEqual("Bound the task.", result.Advice);
        Assert.AreEqual(130L, result.Usage!.TotalTokens);
        Assert.AreEqual(20L, result.Usage.CachedInputTokens);
        Assert.AreEqual(10L, result.Usage.ReasoningOutputTokens);
    }

    [TestMethod]
    public async Task RateLimitDoesNotReplayPaidRequest()
    {
        using var handler = new GatewayHandler(HttpStatusCode.TooManyRequests, "private error");
        using var client = new HttpClient(handler);
        GatewayReview result = await new ResponsesGatewayReviewer(client, new FakeCredential(), Options)
            .ReviewAsync("evidence", TestContext.CancellationToken);

        Assert.AreEqual(429, result.HttpStatus);
        Assert.AreEqual(17, result.RetryAfterSeconds);
        Assert.IsNull(result.Usage);
        Assert.IsNull(result.Advice);
        Assert.AreEqual(1, handler.Calls);
    }

    [TestMethod]
    public async Task IncompleteResponseStillReportsMeasuredUsage()
    {
        using var handler = new GatewayHandler(HttpStatusCode.OK,
            """{"status":"incomplete","usage":{"input_tokens":50,"output_tokens":20,"total_tokens":70}}""");
        using var client = new HttpClient(handler);
        GatewayReview result = await new ResponsesGatewayReviewer(client, new FakeCredential(), Options)
            .ReviewAsync("evidence", TestContext.CancellationToken);

        Assert.AreEqual("Incomplete", result.Status);
        Assert.AreEqual(70L, result.Usage!.TotalTokens);
        Assert.IsNull(result.Advice);
    }

    [TestMethod]
    public async Task MissingOrInvalidUsageIsUnknown()
    {
        using var handler = new GatewayHandler(HttpStatusCode.OK,
            """{"status":"completed","usage":{"input_tokens":50,"output_tokens":20,"total_tokens":100}}""");
        using var client = new HttpClient(handler);
        GatewayReview result = await new ResponsesGatewayReviewer(client, new FakeCredential(), Options)
            .ReviewAsync("evidence", TestContext.CancellationToken);

        Assert.IsNull(result.Usage);
        Assert.AreEqual("NoAdvice", result.Status);
    }

    [TestMethod]
    public async Task ConsentControlsReviewAndEvidenceExcludesRawPlanAndSubject()
    {
        var reviewer = new RecordingReviewer();
        var service = new CloudBudgetService(AnalyzePlanService.CreateDefault(), reviewer, new RecordingLedger());
        var request = new CloudBudgetRequest("Fix PrivateSentinel.cs and run tests.", "model",
            BillingProvider.GitHubCopilot, new BudgetConstraints());

        CloudBudgetResult offline = await service.AnalyzeAsync(request, Caller, TestContext.CancellationToken);
        Assert.IsNull(offline.Review);
        Assert.AreEqual(0, reviewer.Calls);

        CloudBudgetResult reviewed = await service.AnalyzeAsync(request with { AllowAiReview = true },
            Caller, TestContext.CancellationToken);

        Assert.AreEqual(1, reviewer.Calls);
        Assert.IsFalse(reviewer.Evidence!.Contains("PrivateSentinel", StringComparison.Ordinal));
        Assert.IsFalse(reviewer.Evidence.Contains(Caller.AccountLabel, StringComparison.Ordinal));
        Assert.AreEqual(offline.Assessment.Billing.Decision, reviewed.Assessment.Billing.Decision);
        Assert.AreEqual(offline.Assessment.Tokens.CumulativeTokens, reviewed.Assessment.Tokens.CumulativeTokens);
        Assert.AreEqual(30L, reviewed.Review!.Usage!.TotalTokens);
    }

    [TestMethod]
    public async Task ModelFailurePreservesDeterministicForecast()
    {
        var service = new CloudBudgetService(AnalyzePlanService.CreateDefault(), new RecordingReviewer { Fail = true }, new RecordingLedger());
        CloudBudgetResult result = await service.AnalyzeAsync(new CloudBudgetRequest("Fix code and test.", "model",
            BillingProvider.GitHubCopilot, new BudgetConstraints(), true), Caller, TestContext.CancellationToken);

        Assert.AreEqual("ProviderUnavailable", result.Review!.Status);
        Assert.IsNull(result.Review.Usage);
        Assert.IsTrue(result.Assessment.Tokens.CumulativeTokens.P50 > 0);
    }

    [TestMethod]
    public void GatewayRejectsInsecureOrUnconfiguredEndpoint()
    {
        Assert.ThrowsExactly<ArgumentException>(() => (Options with { Endpoint = new Uri("http://example.invalid/v1/responses") }).Validate());
        Assert.ThrowsExactly<ArgumentException>(() => (Options with { ManagedIdentityClientId = "" }).Validate());
        Assert.ThrowsExactly<ArgumentException>(() => (Options with { MaxOutputTokens = 99999 }).Validate());
    }

    [TestMethod]
    public async Task ForeignBillingUnitsCannotBecomeComparable()
    {
        var reviewer = new RecordingReviewer();
        var service = new CloudBudgetService(AnalyzePlanService.CreateDefault(), reviewer, new RecordingLedger());
        var pricing = new ModelPricing(BillingProvider.GitHubCopilot, "model", BillingMode.ApiUsd,
            BudgetUnit.Usd, 1m, 2m, null, 1000, DateTimeOffset.UtcNow, "fixture");
        var request = new CloudBudgetRequest("Fix code and test.", "model", BillingProvider.GitHubCopilot,
            new BudgetConstraints(), true, pricing);

        await Assert.ThrowsExactlyAsync<ArgumentException>(() =>
            service.AnalyzeAsync(request, Caller, TestContext.CancellationToken));
        Assert.AreEqual(0, reviewer.Calls);
    }

    [TestMethod]
    public async Task LedgerFailureBeforeReviewPreventsProviderCall()
    {
        var reviewer = new RecordingReviewer();
        var ledger = new RecordingLedger { FailBegin = true };
        var service = new CloudBudgetService(AnalyzePlanService.CreateDefault(), reviewer, ledger);
        var request = new CloudBudgetRequest("Fix code and test.", "model", BillingProvider.GitHubCopilot,
            new BudgetConstraints(), true);

        await Assert.ThrowsExactlyAsync<CloudLedgerException>(() => service.AnalyzeAsync(request, Caller, TestContext.CancellationToken));
        Assert.AreEqual(0, reviewer.Calls);
    }

    [TestMethod]
    public async Task LedgerRecordsMetricsWithoutPlanOrAdvice()
    {
        var ledger = new RecordingLedger();
        var service = new CloudBudgetService(AnalyzePlanService.CreateDefault(), new RecordingReviewer(), ledger);
        var request = new CloudBudgetRequest("Fix PrivateSentinel.cs and run tests.", "model", BillingProvider.GitHubCopilot,
            new BudgetConstraints(), true);

        CloudBudgetResult result = await service.AnalyzeAsync(request, Caller, TestContext.CancellationToken);

        Assert.AreEqual(Caller, ledger.Caller);
        Assert.AreEqual(result.Assessment.Tokens.EstimateId, ledger.Entry!.Forecast.EstimateId);
        Assert.AreEqual(CloudReviewState.Recorded, ledger.Entry.ReviewState);
        Assert.AreEqual(30L, ledger.Entry.Review!.Usage!.TotalTokens);
        string json = JsonSerializer.Serialize(ledger.Entry);
        Assert.IsFalse(json.Contains("PrivateSentinel", StringComparison.Ordinal));
        Assert.IsFalse(json.Contains("\"advice\"", StringComparison.OrdinalIgnoreCase));
    }

    [TestMethod]
    public async Task FailedCompletionPreservesPendingStateAndReturnsUncertainMetering()
    {
        var ledger = new RecordingLedger { FailComplete = true };
        var reviewer = new RecordingReviewer();
        var service = new CloudBudgetService(AnalyzePlanService.CreateDefault(), reviewer, ledger);
        var request = new CloudBudgetRequest("Fix code and test.", "model", BillingProvider.GitHubCopilot,
            new BudgetConstraints(), true);

        CloudBudgetResult result = await service.AnalyzeAsync(request, Caller, TestContext.CancellationToken);

        Assert.AreEqual("ReviewOutcomeNotConfirmed", result.PersistenceStatus);
        Assert.AreEqual(CloudReviewState.Pending, ledger.Entry!.ReviewState);
        Assert.AreEqual(30L, result.Review!.Usage!.TotalTokens);
        Assert.AreEqual(1, reviewer.Calls);
    }

    private sealed class RecordingLedger : ICloudForecastLedger
    {
        public CloudCaller? Caller { get; private set; }
        public CloudForecastEntry? Entry { get; private set; }
        public bool FailBegin { get; init; }
        public bool FailComplete { get; init; }

        public Task BeginAsync(CloudCaller caller, CloudForecastMetrics forecast, bool reviewRequested, CancellationToken cancellationToken)
        {
            if (FailBegin)
            {
                throw new CloudLedgerException("fixture");
            }

            Caller = caller;
            Entry = new CloudForecastEntry(forecast, reviewRequested ? CloudReviewState.Pending : CloudReviewState.NotRequested, null);
            return Task.CompletedTask;
        }

        public Task CompleteReviewAsync(CloudCaller caller, Guid estimateId, CloudReviewMetrics review, CancellationToken cancellationToken)
        {
            if (FailComplete)
            {
                throw new CloudLedgerException("fixture");
            }

            Entry = Entry! with { ReviewState = CloudReviewState.Recorded, Review = review };
            return Task.CompletedTask;
        }

        public Task<CloudForecastEntry?> ReadAsync(CloudCaller caller, Guid estimateId, CancellationToken cancellationToken) =>
            Task.FromResult(Caller == caller && Entry?.Forecast.EstimateId == estimateId ? Entry : null);
    }

    private sealed class RecordingReviewer : IGatewayReviewer
    {
        public int Calls { get; private set; }
        public string? Evidence { get; private set; }
        public bool Fail { get; init; }

        public Task<GatewayReview> ReviewAsync(string evidence, CancellationToken cancellationToken)
        {
            Calls++;
            Evidence = evidence;
            if (Fail)
            {
                throw new HttpRequestException("synthetic failure");
            }

            return Task.FromResult(new GatewayReview("Completed", "advice", "model",
                new UsageBreakdown(20, 10, null, null, null)));
        }
    }

    private sealed class FakeCredential : TokenCredential
    {
        public string? Scope { get; private set; }

        public override AccessToken GetToken(TokenRequestContext requestContext, CancellationToken cancellationToken)
        {
            Scope = requestContext.Scopes.Single();
            return new AccessToken("fixture-token", DateTimeOffset.UtcNow.AddMinutes(5));
        }

        public override ValueTask<AccessToken> GetTokenAsync(TokenRequestContext requestContext, CancellationToken cancellationToken) =>
            ValueTask.FromResult(GetToken(requestContext, cancellationToken));
    }

    private sealed class GatewayHandler(HttpStatusCode status, string body) : HttpMessageHandler
    {
        public int Calls { get; private set; }
        public string? Body { get; private set; }
        public string? Authorization { get; private set; }
        public Uri? Endpoint { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            Body = await request.Content!.ReadAsStringAsync(cancellationToken);
            Authorization = request.Headers.Authorization?.ToString();
            Endpoint = request.RequestUri;
            var response = new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
            if (status == HttpStatusCode.TooManyRequests)
            {
                response.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(17));
            }

            return response;
        }
    }
}
