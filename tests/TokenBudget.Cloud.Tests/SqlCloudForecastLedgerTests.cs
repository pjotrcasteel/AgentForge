using Microsoft.Data.SqlClient;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TokenBudget.Billing;
using TokenBudget.Cloud.Persistence;
using TokenBudget.Domain;

namespace TokenBudget.Cloud.Tests;

[TestClass]
[TestCategory("SqlIntegration")]
public sealed class SqlCloudForecastLedgerTests
{
    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public async Task PersistsOriginalForecastAndIsolatesTenantAndSubject()
    {
        SqlCloudForecastLedger store = await CreateStoreAsync();
        var caller = new CloudCaller(Guid.NewGuid(), Guid.NewGuid());
        var otherSubject = caller with { ObjectId = Guid.NewGuid() };
        var otherTenant = caller with { TenantId = Guid.NewGuid() };
        CloudForecastMetrics forecast = NewForecast();
        var usage = new CloudReviewMetrics("Completed", "fixture", new UsageBreakdown(100, 25, 10, null, 5), null);
        CancellationToken token = TestContext.CancellationToken;

        await store.BeginAsync(caller, forecast, true, token);
        CloudForecastEntry? pending = await store.ReadAsync(caller, forecast.EstimateId, token);
        Assert.IsNotNull(pending);
        Assert.AreEqual(forecast, pending.Forecast);
        Assert.AreEqual(CloudReviewState.Pending, pending.ReviewState);
        Assert.IsNull(pending.Review);
        Assert.IsNull(await store.ReadAsync(otherSubject, forecast.EstimateId, token));
        Assert.IsNull(await store.ReadAsync(otherTenant, forecast.EstimateId, token));
        await Assert.ThrowsExactlyAsync<CloudLedgerException>(() => store.CompleteReviewAsync(otherSubject, forecast.EstimateId, usage, token));
        await Assert.ThrowsExactlyAsync<CloudLedgerException>(() => store.CompleteReviewAsync(otherTenant, forecast.EstimateId, usage, token));

        await store.CompleteReviewAsync(caller, forecast.EstimateId, usage, token);
        CloudForecastEntry? completed = await store.ReadAsync(caller, forecast.EstimateId, token);
        Assert.IsNotNull(completed);
        Assert.AreEqual(forecast, completed.Forecast);
        Assert.AreEqual(CloudReviewState.Recorded, completed.ReviewState);
        Assert.AreEqual(usage, completed.Review);
        await Assert.ThrowsExactlyAsync<CloudLedgerException>(() => store.CompleteReviewAsync(caller, forecast.EstimateId, usage, token));
        await Assert.ThrowsExactlyAsync<CloudLedgerException>(() => store.BeginAsync(caller, forecast, true, token));
    }

    [TestMethod]
    public async Task OfflineForecastDoesNotPermitAReviewOutcomeAndMissingUsageRemainsUnknown()
    {
        SqlCloudForecastLedger store = await CreateStoreAsync();
        var caller = new CloudCaller(Guid.NewGuid(), Guid.NewGuid());
        CloudForecastMetrics offline = NewForecast();
        CloudForecastMetrics reviewed = NewForecast();
        var failure = new CloudReviewMetrics("ProviderRejected", "fixture", null, 429);
        CancellationToken token = TestContext.CancellationToken;

        await store.BeginAsync(caller, offline, false, token);
        await Assert.ThrowsExactlyAsync<CloudLedgerException>(() => store.CompleteReviewAsync(caller, offline.EstimateId, failure, token));
        CloudForecastEntry? entry = await store.ReadAsync(caller, offline.EstimateId, token);
        Assert.IsNotNull(entry);
        Assert.AreEqual(CloudReviewState.NotRequested, entry.ReviewState);
        Assert.IsNull(entry.Review);

        await store.BeginAsync(caller, reviewed, true, token);
        await store.CompleteReviewAsync(caller, reviewed.EstimateId, failure, token);
        CloudForecastEntry? saved = await store.ReadAsync(caller, reviewed.EstimateId, token);
        Assert.IsNotNull(saved);
        Assert.AreEqual(CloudReviewState.Recorded, saved.ReviewState);
        Assert.AreEqual(failure, saved.Review);
        Assert.IsNull(saved.Review!.Usage);
    }

    private static CloudForecastMetrics NewForecast() => new(Guid.NewGuid(), DateTimeOffset.UtcNow, BillingProvider.GitHubCopilot,
        "fixture", new TokenRange(500, 1000, 1500), BudgetUnit.GitHubAiCredits, null,
        ProviderBudgetDecision.InsufficientEvidence, true, true, "fixture");

    private async Task<SqlCloudForecastLedger> CreateStoreAsync()
    {
        string connectionString = Environment.GetEnvironmentVariable("ABI_TEST_SQL_CONNECTION")
            ?? throw new InvalidOperationException("SQL integration tests require ABI_TEST_SQL_CONNECTION.");
        string schema = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "001-cloud-forecast-ledger.sql"),
            TestContext.CancellationToken);
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(TestContext.CancellationToken);
        await using var command = new SqlCommand(schema, connection);
        await command.ExecuteNonQueryAsync(TestContext.CancellationToken);
        return new SqlCloudForecastLedger(connectionString);
    }
}
