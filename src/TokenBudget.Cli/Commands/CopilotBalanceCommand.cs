using System.Globalization;
using TokenBudget.Billing;
using TokenBudget.Cli.Configuration;

namespace TokenBudget.Cli.Commands;

/// <summary>Refreshes a user-reported Copilot credit snapshot without contacting GitHub.</summary>
internal static class CopilotBalanceCommand
{
    public static Task<int> RunAsync(string[] args)
    {
        if (args.Length != 2)
        {
            Console.Error.WriteLine("Use: agentforge copilot balance");
            return Task.FromResult(1);
        }

        return RunAsync(AgentForgeSettingsStore.ForCurrentUser(), Console.In, Console.Out, TimeProvider.System);
    }

    internal static async Task<int> RunAsync(AgentForgeSettingsStore store, TextReader input, TextWriter output,
        TimeProvider clock, CancellationToken cancellationToken = default)
    {
        try
        {
            AgentForgeSettings previous = await store.LoadAsync(cancellationToken);
            if (!File.Exists(store.FilePath) || previous.Provider != BillingProvider.GitHubCopilot)
            {
                await output.WriteLineAsync("Configure your Copilot account with agentforge setup first.");
                return 2;
            }

            await output.WriteLineAsync("Refresh account-reported AI credits for " + previous.AccountId + " (not SDK-verified).");
            await output.WriteLineAsync("Use the same account and billing period for both figures. Enter unknown if unavailable.");
            await output.WriteLineAsync("Both values must be entered explicitly; blank input cancels without saving.");
            await output.WriteAsync("Current AI-credit allowance: ");
            string? allowanceText = await input.ReadLineAsync(cancellationToken);
            if (string.IsNullOrWhiteSpace(allowanceText))
            {
                await output.WriteLineAsync("Cancelled. No settings changed.");
                return 2;
            }

            decimal? allowance = ParseCredits(allowanceText);
            await output.WriteAsync("Current used AI credits: ");
            string? usedText = await input.ReadLineAsync(cancellationToken);
            if (string.IsNullOrWhiteSpace(usedText))
            {
                await output.WriteLineAsync("Cancelled. No settings changed.");
                return 2;
            }

            decimal? used = ParseCredits(usedText);
            DateTimeOffset? observedAt = allowance.HasValue || used.HasValue ? clock.GetUtcNow() : null;
            await store.SaveAsync(previous with
            {
                MonthlyAllowance = allowance,
                AlreadyUsed = used,
                BalanceObservedAt = observedAt
            }, cancellationToken);

            decimal? remaining = allowance.HasValue && used.HasValue ? Math.Max(0m, allowance.Value - used.Value) : null;
            await output.WriteLineAsync("Saved account-reported credits (not SDK-verified). Remaining: " +
                (remaining?.ToString(CultureInfo.InvariantCulture) ?? "unknown"));
            return 0;
        }
        catch (Exception exception) when (exception is ArgumentException or IOException or InvalidDataException or
            UnauthorizedAccessException or InvalidOperationException or System.Text.Json.JsonException)
        {
            await output.WriteLineAsync("AgentForge Copilot balance: " + exception.Message);
            return 1;
        }
    }

    /// <summary>Parses explicit nonnegative whole credits, or unknown, without locale-dependent separators.</summary>
    internal static decimal? ParseCredits(string text)
    {
        if (string.Equals(text.Trim(), "unknown", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (!long.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out long credits) || credits < 0)
        {
            throw new ArgumentException("Enter nonnegative whole AI credits without separators, e.g. 30000.");
        }

        return credits;
    }
}
