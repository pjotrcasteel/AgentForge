using TokenBudget.Domain;

namespace TokenBudget.Cloud.Gateway;

/// <summary>One advisory response and its separate provider-reported token evidence.</summary>
public sealed record GatewayReview(string Status, string? Advice, string Deployment, UsageBreakdown? Usage, int? HttpStatus = null,
    int? RetryAfterSeconds = null);

/// <summary>Stateless budget advice; no execution tools or mutable conversation history.</summary>
public interface IGatewayReviewer
{
    Task<GatewayReview> ReviewAsync(string evidence, CancellationToken cancellationToken);
}
