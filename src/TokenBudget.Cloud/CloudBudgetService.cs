using System.Text.Json;
using TokenBudget.Application;
using TokenBudget.Billing;
using TokenBudget.Cloud.Gateway;
using TokenBudget.Cloud.Persistence;
using TokenBudget.Domain;

namespace TokenBudget.Cloud;

/// <summary>Caller-supplied scenario inputs, not verified account metering.</summary>
public sealed record CloudBudgetRequest(string Plan, string ModelId, BillingProvider Provider, BudgetConstraints Budget,
    bool AllowAiReview = false, ModelPricing? Pricing = null, decimal? Remaining = null, DateTimeOffset? BalanceObservedAt = null);

/// <summary>Separate authoritative forecast and optional AI advice with its own token consumption.</summary>
public sealed record CloudBudgetResult(ProviderBudgetAssessment Assessment, GatewayReview? Review, string PersistenceStatus = "Recorded");

/// <summary>Cloud-safe budget analysis without filesystem access or upload of raw plan text to the reviewer.</summary>
public sealed class CloudBudgetService(AnalyzePlanService analyzer, IGatewayReviewer reviewer, ICloudForecastLedger ledger)
{
    public async Task<CloudBudgetResult> AnalyzeAsync(CloudBudgetRequest request, CloudCaller caller, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(caller);
        if (caller.TenantId == Guid.Empty || caller.ObjectId == Guid.Empty)
        {
            throw new ArgumentException("Invalid authenticated identity.");
        }
        if (string.IsNullOrWhiteSpace(request.Plan) || request.Plan.Length > 40_000 || string.IsNullOrWhiteSpace(request.ModelId) ||
            request.ModelId.Length > 128 || !Enum.IsDefined(request.Provider) || request.Budget is null || request.Remaining is < 0 ||
            (request.Remaining.HasValue && !request.BalanceObservedAt.HasValue))
        {
            throw new ArgumentException("Supply a bounded task, valid provider/model, budget and timestamp for any remaining allowance.");
        }

        ExecutionTarget target = request.Provider switch
        {
            BillingProvider.GitHubCopilot => ExecutionTarget.GitHubCopilot,
            BillingProvider.OpenAiApi => ExecutionTarget.OpenAiResponses,
            BillingProvider.AnthropicApi => ExecutionTarget.AnthropicMessages,
            BillingProvider.CodexSubscription => ExecutionTarget.CodexCli,
            BillingProvider.ChatGptSubscription => ExecutionTarget.ChatGptWork,
            _ => throw new ArgumentException("Unsupported provider.")
        };
        if (request.Pricing is { } pricing && !IsCompatiblePricing(request.Provider, pricing))
        {
            throw new ArgumentException("Pricing mode and unit must match the requested provider.");
        }

        var account = new ProviderAccount(request.Provider, caller.AccountLabel);
        BudgetUnit unit = request.Pricing?.Unit ?? (request.Provider switch
        {
            BillingProvider.GitHubCopilot => BudgetUnit.GitHubAiCredits,
            BillingProvider.OpenAiApi or BillingProvider.AnthropicApi => BudgetUnit.Usd,
            _ => BudgetUnit.ProviderQuotaUnits
        });
        BudgetSnapshot[] quotas = request.Remaining.HasValue
            ? [new BudgetSnapshot(account, unit, null, null, request.Remaining, request.BalanceObservedAt!.Value, null, "caller-supplied scenario")]
            : [];
        ModelPricing[] prices = request.Pricing is null ? [] : [request.Pricing with { Source = "caller-supplied scenario" }];
        if (prices.Any(price => price.Provider != request.Provider || !string.Equals(price.ModelId, request.ModelId, StringComparison.OrdinalIgnoreCase)))
        {
            throw new ArgumentException("Price provider and model must match the requested scenario.");
        }

        var service = new ProviderBudgetAssessmentService(analyzer, new ConfiguredPricingProvider(request.Provider, prices),
            new ConfiguredBudgetAdapter(request.Provider, quotas), new BudgetPolicyEvaluator(), new PromptScopeAdvisor());
        var plan = new AnalyzePlanRequest(request.Plan, request.ModelId, target, request.Budget, AllowProviderUpload: false);
        ProviderBudgetAssessment assessment = await service.AnalyzeAsync(new ProviderBudgetRequest(plan, account,
            new ProviderBudgetPolicy(), new WorkloadAssumptions()), cancellationToken);
        await ledger.BeginAsync(caller, CloudForecastMetrics.From(assessment), request.AllowAiReview, cancellationToken);
        if (!request.AllowAiReview)
        {
            return new CloudBudgetResult(assessment, null);
        }

        // Deliberately omit raw plan, milestone descriptions, account identity, price-source labels and repository paths.
        string evidence = JsonSerializer.Serialize(new
        {
            assessment.Tokens.CumulativeTokens,
            assessment.Tokens.PeakContextTokens,
            TokenDecision = assessment.Tokens.Decision.ToString(),
            Confidence = assessment.Tokens.Confidence.ToString(),
            MilestoneCount = assessment.Tokens.Milestones.Count,
            BudgetDecision = assessment.Billing.Decision.ToString(),
            Unit = assessment.Billing.Unit.ToString(),
            assessment.Billing.Costs,
            assessment.Billing.RemainingBefore,
            assessment.Billing.PricingStale,
            assessment.Billing.QuotaStale,
            assessment.Billing.RequiresHumanApproval,
            assessment.Prompt.TooBroad,
            assessment.Prompt.MentionsTesting
        });
        GatewayReview review;
        try
        {
            review = await reviewer.ReviewAsync(evidence, cancellationToken);
        }
        catch (Exception exception) when (exception is HttpRequestException or Azure.Identity.AuthenticationFailedException or TimeoutException ||
            exception is OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            review = new GatewayReview("ProviderUnavailable", null, "unavailable", null);
        }

        try
        {
            await ledger.CompleteReviewAsync(caller, assessment.Tokens.EstimateId, CloudReviewMetrics.From(review), cancellationToken);
        }
        catch (CloudLedgerException)
        {
            // The provider may have billed this request. Preserve the result and expose the uncertain durable outcome.
            return new CloudBudgetResult(assessment, review, "ReviewOutcomeNotConfirmed");
        }

        return new CloudBudgetResult(assessment, review);
    }
    private static bool IsCompatiblePricing(BillingProvider provider, ModelPricing pricing) => provider switch
    {
        BillingProvider.GitHubCopilot => pricing.Mode == BillingMode.MeteredAiCredits && pricing.Unit == BudgetUnit.GitHubAiCredits,
        BillingProvider.OpenAiApi or BillingProvider.AnthropicApi => pricing.Mode == BillingMode.ApiUsd && pricing.Unit == BudgetUnit.Usd,
        _ => false
    };
}
