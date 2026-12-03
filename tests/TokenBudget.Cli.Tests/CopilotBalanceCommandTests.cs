using Microsoft.VisualStudio.TestTools.UnitTesting;
using TokenBudget.Billing;
using TokenBudget.Cli.Commands;
using TokenBudget.Cli.Configuration;

namespace TokenBudget.Cli.Tests;

[TestClass]
public sealed class CopilotBalanceCommandTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 3, 10, 0, 0, TimeSpan.Zero);

    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public async Task RefreshPreservesPreferencesAndRecordsExplicitSnapshot()
    {
        await WithStoreAsync(async store =>
        {
            var previous = new AgentForgeSettings(BillingProvider.GitHubCopilot, "chosen-model", "personal",
                30_000m, 9_000m, true, Now.AddDays(-10));
            await store.SaveAsync(previous, TestContext.CancellationToken);
            using var output = new StringWriter();

            int status = await RunAsync(store, "30000\n29000\n", output);

            Assert.AreEqual(0, status);
            Assert.AreEqual(previous with { AlreadyUsed = 29_000m, BalanceObservedAt = Now },
                await store.LoadAsync(TestContext.CancellationToken));
            StringAssert.Contains(output.ToString(), "Remaining: 1000");
            StringAssert.Contains(output.ToString(), "not SDK-verified");
        });
    }

    [TestMethod]
    [DataRow("30000\n30000\n", "Remaining: 0")]
    [DataRow("30000\n32000\n", "Remaining: 0")]
    [DataRow("unknown\n0\n", "Remaining: unknown")]
    [DataRow("30000\nunknown\n", "Remaining: unknown")]
    public async Task RemainingIsZeroOnlyWhenKnownAndExhausted(string input, string expected)
    {
        await WithStoreAsync(async store =>
        {
            await store.SaveAsync(new AgentForgeSettings(BillingProvider.GitHubCopilot, "model", "personal"),
                TestContext.CancellationToken);
            using var output = new StringWriter();

            Assert.AreEqual(0, await RunAsync(store, input, output));
            StringAssert.Contains(output.ToString(), expected);
            Assert.AreEqual(Now, (await store.LoadAsync(TestContext.CancellationToken)).BalanceObservedAt);
        });
    }

    [TestMethod]
    public async Task ExplicitlyUnknownValuesClearOldSnapshot()
    {
        await WithStoreAsync(async store =>
        {
            var previous = new AgentForgeSettings(BillingProvider.GitHubCopilot, "model", "personal",
                30_000m, 9_000m, BalanceObservedAt: Now.AddDays(-1));
            await store.SaveAsync(previous, TestContext.CancellationToken);

            Assert.AreEqual(0, await RunAsync(store, "unknown\nunknown\n", TextWriter.Null));

            Assert.AreEqual(previous with { MonthlyAllowance = null, AlreadyUsed = null, BalanceObservedAt = null },
                await store.LoadAsync(TestContext.CancellationToken));
        });
    }

    [TestMethod]
    [DataRow("", 2)]
    [DataRow("30000\n", 2)]
    [DataRow("30000\n\n", 2)]
    [DataRow("30,000\n1\n", 1)]
    [DataRow("30000\n-1\n", 1)]
    public async Task CancellationOrInvalidValuesDoNotWriteSettings(string input, int expectedStatus)
    {
        await WithStoreAsync(async store =>
        {
            await store.SaveAsync(new AgentForgeSettings(BillingProvider.GitHubCopilot, "model", "personal",
                30_000m, 9_000m, BalanceObservedAt: Now.AddDays(-1)), TestContext.CancellationToken);
            string original = await File.ReadAllTextAsync(store.FilePath, TestContext.CancellationToken);

            Assert.AreEqual(expectedStatus, await RunAsync(store, input, TextWriter.Null));
            Assert.AreEqual(original, await File.ReadAllTextAsync(store.FilePath, TestContext.CancellationToken));
        });
    }

    [TestMethod]
    public async Task MissingSetupOrOtherProviderDoesNotWriteSettings()
    {
        await WithStoreAsync(async store =>
        {
            Assert.AreEqual(2, await RunAsync(store, "30000\n0\n", TextWriter.Null));
            Assert.IsFalse(File.Exists(store.FilePath));

            var settings = new AgentForgeSettings(BillingProvider.OpenAiApi, "model", "personal");
            await store.SaveAsync(settings, TestContext.CancellationToken);
            Assert.AreEqual(2, await RunAsync(store, "30000\n0\n", TextWriter.Null));
            Assert.AreEqual(settings, await store.LoadAsync(TestContext.CancellationToken));
        });
    }

    [TestMethod]
    public async Task SetupKeepsOriginalTimestampForUnchangedDefaults()
    {
        await WithStoreAsync(async store =>
        {
            var previous = new AgentForgeSettings(BillingProvider.GitHubCopilot, "model", "personal",
                30_000m, 9_000m, true, Now.AddDays(-10));
            await store.SaveAsync(previous, TestContext.CancellationToken);

            Assert.AreEqual(0, await SetupCommand.RunAsync(store, new StringReader("\n\n\n\n\n\n"), TextWriter.Null));
            Assert.AreEqual(previous, await store.LoadAsync(TestContext.CancellationToken));
        });
    }

    [TestMethod]
    public async Task SetupChangingAccountCannotReusePreviousBalanceOrConsent()
    {
        await WithStoreAsync(async store =>
        {
            var previous = new AgentForgeSettings(BillingProvider.GitHubCopilot, "model", "personal",
                30_000m, 9_000m, true, Now.AddDays(-10));
            await store.SaveAsync(previous, TestContext.CancellationToken);

            Assert.AreEqual(0, await SetupCommand.RunAsync(store, new StringReader("\n\nwork\n\n\n\n"), TextWriter.Null));
            Assert.AreEqual(new AgentForgeSettings(BillingProvider.GitHubCopilot, "model", "work"),
                await store.LoadAsync(TestContext.CancellationToken));
        });
    }

    [TestMethod]
    public async Task SetupMixingNewAndRetainedValuesCannotRefreshObservation()
    {
        await WithStoreAsync(async store =>
        {
            var previous = new AgentForgeSettings(BillingProvider.GitHubCopilot, "model", "personal",
                30_000m, 9_000m, BalanceObservedAt: Now.AddDays(-10));
            await store.SaveAsync(previous, TestContext.CancellationToken);

            Assert.AreEqual(0, await SetupCommand.RunAsync(store, new StringReader("\n\n\n\n10000\n\n"), TextWriter.Null));
            Assert.AreEqual(previous with { AlreadyUsed = 10_000m, BalanceObservedAt = null },
                await store.LoadAsync(TestContext.CancellationToken));
        });
    }

    private Task<int> RunAsync(AgentForgeSettingsStore store, string input, TextWriter output) =>
        CopilotBalanceCommand.RunAsync(store, new StringReader(input), output, new FixedClock(), TestContext.CancellationToken);

    private static async Task WithStoreAsync(Func<AgentForgeSettingsStore, Task> run)
    {
        string directory = Path.Combine(Path.GetTempPath(), "agentforge-balance-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            await run(new AgentForgeSettingsStore(Path.Combine(directory, "settings.json")));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
