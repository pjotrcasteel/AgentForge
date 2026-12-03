using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TokenBudget.Billing;
using TokenBudget.Cli.Commands;
using TokenBudget.Cli.Configuration;
using TokenBudget.Domain;
using TokenBudget.Telemetry;

namespace TokenBudget.Cli.Tests;

[TestClass]
public sealed class ForecastUsageTests
{
    private static readonly DateTimeOffset ForecastTime = new(2026, 11, 2, 8, 0, 0, TimeSpan.Zero);
    private static readonly ProviderAccount Account = new(BillingProvider.GitHubCopilot, "test-account");
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public void ComparisonSeparatesMeasuredTokensFromProvisionalCredits()
    {
        CompletedRunComparison result = ForecastReconciliation.Compare(Receipt(), Observation());

        Assert.AreEqual(1000L, result.ActualTokens);
        Assert.AreEqual(1d, result.ActualToP50Ratio);
        Assert.IsTrue(result.WithinTokenP90);
        Assert.AreEqual(8m, result.ReportedAiCredits);
        Assert.IsNull(result.ComparableActualCredits);
        Assert.IsNull(result.WithinCreditP90);
    }

    [TestMethod]
    public void VerifiedCompatibleCreditsAndTokenOverrunAreComparedIndependently()
    {
        ActualUsageObservation actual = Observation() with
        {
            Usage = new UsageBreakdown(1500, 200, null, null, null),
            AiCredits = 21m,
            CreditsVerified = true
        };
        CompletedRunComparison result = ForecastReconciliation.Compare(Receipt(), actual);

        Assert.AreEqual(1700L, result.ActualTokens);
        Assert.IsFalse(result.WithinTokenP90);
        Assert.AreEqual(21m, result.ComparableActualCredits);
        Assert.AreEqual(false, result.WithinCreditP90);
    }

    [TestMethod]
    public void VerifiedCreditsWithoutForecastPriceRemainNonComparable()
    {
        ForecastReceipt receipt = Receipt() with { Costs = null, CostUnit = null };
        CompletedRunComparison result = ForecastReconciliation.Compare(receipt, Observation() with { CreditsVerified = true });

        Assert.IsTrue(result.WithinTokenP90);
        Assert.IsNull(result.WithinCreditP90);
    }

    [TestMethod]
    public void InvalidProvenanceIsRejectedBeforeBinding()
    {
        ActualUsageObservation actual = Observation();
        ActualUsageObservation[] invalid =
        [
            actual with { Account = Account with { AccountId = "other" } },
            actual with { Models = ["another-model"] },
            actual with { Models = ["model", "another-model"] },
            actual with { IsCumulative = false },
            actual with { ObservedAt = ForecastTime.AddSeconds(-1) },
            actual with { AiCredits = null, CreditsVerified = true }
        ];

        foreach (ActualUsageObservation item in invalid)
        {
            Assert.ThrowsExactly<ArgumentException>(() => ForecastReconciliation.Bind(Receipt(), item));
        }

        Assert.ThrowsExactly<ArgumentException>(() =>
            ForecastReconciliation.Bind(Receipt() with { CostUnit = BudgetUnit.Usd }, actual));
        Assert.ThrowsExactly<ArgumentException>(() =>
            ForecastReconciliation.Bind(Receipt() with { Tokens = new TokenRange(100, 50, 500) }, actual));
    }

    [TestMethod]
    public async Task PreflightExportsOnlyMetricsAndWillNotOverwriteReceipt()
    {
        await WithDirectory(async directory =>
        {
            var store = new AgentForgeSettingsStore(Path.Combine(directory, "settings.json"));
            await store.SaveAsync(new AgentForgeSettings(BillingProvider.GitHubCopilot, "model", "test-account"));
            string path = Path.Combine(directory, "receipt.json");
            using var output = new StringWriter();
            const string prompt = "Fix PrivateSentinel.cs and add tests.";

            int status = await QuickPreflightCommand.RunAsync(["preflight", prompt], store, TextReader.Null, output,
                directory, cancellationToken: TestContext.CancellationToken, receiptPath: path);

            Assert.AreEqual(4, status);
            string json = await File.ReadAllTextAsync(path, TestContext.CancellationToken);
            Assert.IsFalse(json.Contains("PrivateSentinel", StringComparison.Ordinal));
            Assert.IsFalse(json.Contains(directory, StringComparison.Ordinal));
            ForecastReceipt? receipt = JsonSerializer.Deserialize<ForecastReceipt>(json, JsonOptions);
            Assert.IsNotNull(receipt);
            Assert.AreEqual(Account, receipt.Account);
            Assert.AreEqual("model", receipt.ModelId);
            Assert.IsNull(receipt.Costs);
            Assert.IsTrue(receipt.Tokens.P50 > 0);

            int repeat = await QuickPreflightCommand.RunAsync(["preflight", "Different task"], store, TextReader.Null,
                output, directory, cancellationToken: TestContext.CancellationToken, receiptPath: path);

            Assert.AreEqual(1, repeat);
            Assert.AreEqual(json, await File.ReadAllTextAsync(path, TestContext.CancellationToken));
        });
    }

    [TestMethod]
    public async Task ReconcilePersistsOriginalForecastAndDeduplicatesReplay()
    {
        await WithDirectory(async directory =>
        {
            string receiptPath = Path.Combine(directory, "receipt.json");
            string actualPath = Path.Combine(directory, "session.json");
            string db = Path.Combine(directory, "history.db");
            await ForecastUsageCommand.WriteReceiptAsync(receiptPath, Receipt(), TestContext.CancellationToken);
            await File.WriteAllTextAsync(actualPath, JsonSerializer.Serialize(
                new ProviderSessionCheckpoint(Observation(), true), JsonOptions), TestContext.CancellationToken);
            string[] args = ["reconcile", actualPath, "--forecast", receiptPath, "--db", db];
            using var output = new StringWriter();
            using var errors = new StringWriter();

            Assert.AreEqual(0, await ForecastUsageCommand.ReconcileAsync(args, output, errors, TestContext.CancellationToken));
            StringAssert.Contains(output.ToString(), "Inserted");
            output.GetStringBuilder().Clear();
            Assert.AreEqual(0, await ForecastUsageCommand.ReconcileAsync(args, output, errors, TestContext.CancellationToken));
            StringAssert.Contains(output.ToString(), "Duplicate");
            ProviderSessionHistorySummary history = await new SqliteProviderSessionStore(db).SummarizeAsync(
                Account, "model", TestContext.CancellationToken);
            Assert.AreEqual(1, history.MatchedCompletedSessions);
            Assert.AreEqual(0, history.VerifiedCostMatches);
            Assert.AreEqual(string.Empty, errors.ToString());
        });
    }

    [TestMethod]
    public async Task ReconcileRejectsIncompleteSessionWithoutCreatingLedger()
    {
        await WithDirectory(async directory =>
        {
            string receiptPath = Path.Combine(directory, "receipt.json");
            string actualPath = Path.Combine(directory, "session.json");
            string db = Path.Combine(directory, "history.db");
            await ForecastUsageCommand.WriteReceiptAsync(receiptPath, Receipt(), TestContext.CancellationToken);
            await File.WriteAllTextAsync(actualPath, JsonSerializer.Serialize(
                new ProviderSessionCheckpoint(Observation(), false), JsonOptions), TestContext.CancellationToken);
            using var output = new StringWriter();
            using var errors = new StringWriter();

            int status = await ForecastUsageCommand.ReconcileAsync(
                ["reconcile", actualPath, "--forecast", receiptPath, "--db", db], output, errors, TestContext.CancellationToken);

            Assert.AreEqual(1, status);
            Assert.IsFalse(File.Exists(db));
            Assert.AreEqual(string.Empty, output.ToString());
            StringAssert.Contains(errors.ToString(), "explicitly completed");
        });
    }

    private static ForecastReceipt Receipt() => new(1, Guid.Parse("a85fb76d-6dca-458e-8bc2-608b3dc1d218"), Account,
        "model", ForecastTime, new TokenRange(500, 1000, 1500), new CostRange(3m, 10m, 20m), BudgetUnit.GitHubAiCredits, "test");

    private static ActualUsageObservation Observation() => new(Account, "test-session",
        new UsageBreakdown(800, 200, null, null, null), 8m, null, ForecastTime.AddHours(1), "fixture", ["model"], IsCumulative: true);

    private static async Task WithDirectory(Func<string, Task> test)
    {
        string directory = Path.Combine(Path.GetTempPath(), "forecast-receipt-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            await test(directory);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
