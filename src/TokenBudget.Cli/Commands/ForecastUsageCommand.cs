using System.Text.Json;
using System.Text.Json.Serialization;
using TokenBudget.Cli.Configuration;
using TokenBudget.Telemetry;

namespace TokenBudget.Cli.Commands;

/// <summary>Explicit local receipt export and completed-session reconciliation; no provider execution or prompt persistence.</summary>
internal static class ForecastUsageCommand
{
    private const long MaxJsonBytes = 1024 * 1024;
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public static async Task<int> ForecastAsync(string[] args)
    {
        try
        {
            if (args.Length != 4)
            {
                throw new ArgumentException("Expected: agentforge forecast <prompt-or-plan.md> --output <new-receipt.json>.");
            }

            CliOptions options = CliOptions.Parse(args, 2, "output");
            return await QuickPreflightCommand.RunAsync(["preflight", args[1]], AgentForgeSettingsStore.ForCurrentUser(),
                Console.In, Console.Out, Directory.GetCurrentDirectory(), receiptPath: options.Require("output"));
        }
        catch (Exception exception) when (exception is ArgumentException or IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine("AgentForge forecast: " + exception.Message);
            return 1;
        }
    }

    internal static async Task WriteReceiptAsync(string path, ForecastReceipt receipt, CancellationToken cancellationToken)
    {
        // CreateNew avoids overwriting the original plan, prior forecasts or any existing file.
        await using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        await JsonSerializer.SerializeAsync(stream, receipt, Options, cancellationToken);
    }

    public static Task<int> ReconcileAsync(string[] args) => ReconcileAsync(args, Console.Out, Console.Error);

    internal static async Task<int> ReconcileAsync(string[] args, TextWriter output, TextWriter diagnostics,
        CancellationToken cancellationToken = default)
    {
        try
        {
            if (args.Length < 2)
            {
                throw new ArgumentException("Expected: agentforge reconcile <completed-session.json> --forecast <receipt.json> --db <history.db>.");
            }

            CliOptions options = CliOptions.Parse(args, 2, "forecast", "db");
            ForecastReceipt receipt = await ReadAsync<ForecastReceipt>(options.Require("forecast"), cancellationToken);
            ProviderSessionCheckpoint checkpoint = await ReadAsync<ProviderSessionCheckpoint>(args[1], cancellationToken);
            if (!checkpoint.Completed || checkpoint.Match is not null)
            {
                throw new ArgumentException("Supply an explicitly completed cumulative session with no embedded forecast match.");
            }

            ProviderSessionCheckpoint matched = ForecastReconciliation.Bind(receipt, checkpoint.Observation);
            var store = new SqliteProviderSessionStore(options.Require("db"));
            ProviderSessionIngestResult result = await store.IngestAsync(matched, cancellationToken);
            ProviderSessionCheckpoint saved = await store.GetAsync(receipt.Account, matched.Observation.SessionId, cancellationToken)
                ?? throw new InvalidOperationException("The saved session could not be retrieved.");
            CompletedRunComparison comparison = ForecastReconciliation.Compare(receipt, saved.Observation);
            await output.WriteLineAsync(JsonSerializer.Serialize(new { Ingestion = result, Comparison = comparison }, Options));
            return 0;
        }
        catch (Exception exception) when (exception is ArgumentException or IOException or UnauthorizedAccessException or
            JsonException or InvalidOperationException or OverflowException or Microsoft.Data.Sqlite.SqliteException)
        {
            await diagnostics.WriteLineAsync("AgentForge reconcile: " + exception.Message);
            return 1;
        }
    }

    private static async Task<T> ReadAsync<T>(string path, CancellationToken cancellationToken) where T : class
    {
        if (!File.Exists(path) || new FileInfo(path).Length > MaxJsonBytes)
        {
            throw new ArgumentException("Supply an existing JSON file no larger than 1 MiB.");
        }

        await using var stream = File.OpenRead(path);
        return await JsonSerializer.DeserializeAsync<T>(stream, Options, cancellationToken)
            ?? throw new ArgumentException("Invalid JSON evidence.");
    }
}
