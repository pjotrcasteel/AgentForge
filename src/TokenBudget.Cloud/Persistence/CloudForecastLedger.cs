using TokenBudget.Billing;
using TokenBudget.Cloud.Gateway;
using TokenBudget.Domain;

namespace TokenBudget.Cloud.Persistence;

/// <summary>Identity derived exclusively from authenticated tenant and object identifier claims.</summary>
public sealed record CloudCaller(Guid TenantId, Guid ObjectId)
{
    /// <summary>Stable account label used by the deterministic scenario evaluator.</summary>
    public string AccountLabel => $"{TenantId:D}:{ObjectId:D}";
}

/// <summary>Forecast metrics only; no source text, repository details, advice or credentials.</summary>
public sealed record CloudForecastMetrics(Guid EstimateId, DateTimeOffset GeneratedAt, BillingProvider Provider,
    string ModelId, TokenRange Tokens, BudgetUnit CostUnit, CostRange? Costs,
    ProviderBudgetDecision Decision, bool RequiresHumanApproval, bool PricingStale, string EstimatorVersion)
{
    /// <summary>Capture the original estimate without making stale prices current.</summary>
    public static CloudForecastMetrics From(ProviderBudgetAssessment assessment) => new(
        assessment.Tokens.EstimateId, assessment.Tokens.GeneratedAt, assessment.Billing.Account.Provider,
        assessment.Tokens.ModelId, assessment.Tokens.CumulativeTokens, assessment.Billing.Unit,
        assessment.Billing.PricingStale ? null : assessment.Billing.Costs, assessment.Billing.Decision,
        assessment.Billing.RequiresHumanApproval, assessment.Billing.PricingStale, assessment.Tokens.EstimatorVersion);
}

/// <summary>Model-call evidence, independently measured from the forecasted development task.</summary>
public sealed record CloudReviewMetrics(string Status, string Deployment, UsageBreakdown? Usage, int? HttpStatus)
{
    /// <summary>Exclude model-generated advice from persistent evidence.</summary>
    public static CloudReviewMetrics From(GatewayReview review) => new(review.Status, review.Deployment, review.Usage, review.HttpStatus);
}

/// <summary>Pending means the final model outcome is unknown, not zero consumption.</summary>
public enum CloudReviewState { NotRequested, Pending, Recorded }

/// <summary>Original forecast and independently recorded review evidence.</summary>
public sealed record CloudForecastEntry(CloudForecastMetrics Forecast, CloudReviewState ReviewState, CloudReviewMetrics? Review);

/// <summary>All operations are explicitly scoped by the authenticated caller.</summary>
public interface ICloudForecastLedger
{
    Task BeginAsync(CloudCaller caller, CloudForecastMetrics forecast, bool reviewRequested, CancellationToken cancellationToken);
    Task CompleteReviewAsync(CloudCaller caller, Guid estimateId, CloudReviewMetrics review, CancellationToken cancellationToken);
    Task<CloudForecastEntry?> ReadAsync(CloudCaller caller, Guid estimateId, CancellationToken cancellationToken);
}

/// <summary>Persistence failure; never interpreted as a successful durable write.</summary>
public sealed class CloudLedgerException(string message, Exception? innerException = null) : Exception(message, innerException);
