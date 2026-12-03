using TokenBudget.Billing;
using TokenBudget.Domain;

namespace TokenBudget.Telemetry;

/// <summary>Metrics-only forecast evidence captured before execution; contains no task text or repository paths.</summary>
public sealed record ForecastReceipt(int Version, Guid EstimateId, ProviderAccount Account, string ModelId,
    DateTimeOffset GeneratedAt, TokenRange Tokens, CostRange? Costs, BudgetUnit? CostUnit, string EstimatorVersion);

/// <summary>Actual and predicted values for one operator-matched completed session.</summary>
public sealed record CompletedRunComparison(Guid EstimateId, ProviderAccount Account, string ModelId, string SessionId,
    TokenRange PredictedTokens, long ActualTokens, double ActualToP50Ratio, bool WithinTokenP90,
    CostRange? PredictedCosts, BudgetUnit? CostUnit, decimal? ReportedAiCredits, bool CreditsVerified,
    decimal? ComparableActualCredits, bool? WithinCreditP90, string EvidenceNote);

/// <summary>Validates receipt provenance and compares compatible metrics without changing forecast policy.</summary>
public static class ForecastReconciliation
{
    /// <summary>Capture the original forecast, omitting unusable or stale cost evidence.</summary>
    public static ForecastReceipt Capture(ProviderBudgetAssessment assessment)
    {
        ArgumentNullException.ThrowIfNull(assessment);
        EstimateReport estimate = assessment.Tokens;
        ProviderCostForecast billing = assessment.Billing;
        CostRange? costs = !billing.PricingStale && billing.Costs is { P50: > 0 } ? billing.Costs : null;
        var receipt = new ForecastReceipt(1, estimate.EstimateId, billing.Account, estimate.ModelId, estimate.GeneratedAt,
            estimate.CumulativeTokens, costs, costs is null ? null : billing.Unit, estimate.EstimatorVersion);
        ValidateReceipt(receipt);
        return receipt;
    }

    /// <summary>Bind only an explicitly completed cumulative single-model observation to a compatible receipt.</summary>
    public static ProviderSessionCheckpoint Bind(ForecastReceipt receipt, ActualUsageObservation observation)
    {
        ValidateReceipt(receipt);
        ArgumentNullException.ThrowIfNull(observation);
        if (observation.Account != receipt.Account || observation.Models is not [var measuredModel] ||
            !string.Equals(measuredModel, receipt.ModelId, StringComparison.OrdinalIgnoreCase) ||
            !observation.IsCumulative || observation.ObservedAt < receipt.GeneratedAt ||
            string.IsNullOrWhiteSpace(observation.SessionId) || observation.Usage is null ||
            observation.Usage.InputTokens < 0 || observation.Usage.OutputTokens < 0 ||
            observation.AiCredits is < 0 || (observation.CreditsVerified && observation.AiCredits is null))
        {
            throw new ArgumentException("Observation must be cumulative, single-model, account-matched and collected after the forecast.");
        }

        _ = observation.Usage.TotalTokens;
        return new ProviderSessionCheckpoint(observation, true, new ProviderForecastBinding(receipt.EstimateId,
            receipt.Account.Provider, receipt.ModelId, receipt.Tokens, receipt.Costs, receipt.CostUnit));
    }

    /// <summary>Compare the persisted cumulative totals, retaining provisional credit evidence as non-comparable.</summary>
    public static CompletedRunComparison Compare(ForecastReceipt receipt, ActualUsageObservation observation)
    {
        _ = Bind(receipt, observation);
        long total = observation.Usage.TotalTokens;
        decimal? comparableCredits = receipt.Account.Provider == BillingProvider.GitHubCopilot &&
            receipt.CostUnit == BudgetUnit.GitHubAiCredits && receipt.Costs is not null && observation.CreditsVerified
            ? observation.AiCredits : null;
        return new CompletedRunComparison(receipt.EstimateId, receipt.Account, receipt.ModelId, observation.SessionId,
            receipt.Tokens, total, (double)total / receipt.Tokens.P50, total <= receipt.Tokens.P90,
            receipt.Costs, receipt.CostUnit, observation.AiCredits, observation.CreditsVerified, comparableCredits,
            comparableCredits.HasValue ? comparableCredits.Value <= receipt.Costs!.P90 : null,
            "Execution scope, completion and billing verification are caller assertions; this is observational evidence, not proof of savings.");
    }

    private static void ValidateReceipt(ForecastReceipt receipt)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        if (receipt.Version != 1 || receipt.EstimateId == Guid.Empty || receipt.Account is null ||
            !Enum.IsDefined(receipt.Account.Provider) || string.IsNullOrWhiteSpace(receipt.Account.AccountId) ||
            receipt.Account.AccountId.Length > 128 || string.IsNullOrWhiteSpace(receipt.ModelId) ||
            receipt.ModelId.Length > 128 || receipt.ModelId == "unconfigured-model" || receipt.GeneratedAt == default ||
            string.IsNullOrWhiteSpace(receipt.EstimatorVersion) || receipt.Tokens is not { P50: > 0 } tokens ||
            tokens.P10 < 0 || tokens.P10 > tokens.P50 || tokens.P90 < tokens.P50 ||
            !ValidCosts(receipt))
        {
            throw new ArgumentException("Invalid forecast receipt. Configure a model and capture a valid forecast before execution.");
        }
    }

    private static bool ValidCosts(ForecastReceipt receipt)
    {
        if (receipt.Costs is not { } costs)
        {
            return receipt.CostUnit is null;
        }

        BudgetUnit? expected = receipt.Account.Provider switch
        {
            BillingProvider.GitHubCopilot => BudgetUnit.GitHubAiCredits,
            BillingProvider.OpenAiApi or BillingProvider.AnthropicApi => BudgetUnit.Usd,
            _ => null
        };
        return expected.HasValue && receipt.CostUnit == expected && costs.P50 > 0 &&
            costs.P10 >= 0 && costs.P10 <= costs.P50 && costs.P90 >= costs.P50;
    }
}
