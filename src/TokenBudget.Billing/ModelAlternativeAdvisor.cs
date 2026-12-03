using TokenBudget.Domain;

namespace TokenBudget.Billing;

/// <summary>Identifies price-only model candidates without inventing quality or capability equivalence.</summary>
public sealed class ModelAlternativeAdvisor
{
    /// <summary>Compare current catalog pricing against the same token workload and billing unit.</summary>
    public IReadOnlyList<ModelCostAlternative> FindCheaperModels(TokenUsageForecast? tokens, ModelPricing? selected,
        IEnumerable<ModelPricing> candidates, WorkloadAssumptions assumptions) =>
        FindCheaperModels(tokens, selected, candidates, assumptions, DateTimeOffset.UtcNow, TimeSpan.FromHours(24));

    /// <summary>Compare only fresh, unambiguous prices with an explicitly supplied observation time and maximum age.</summary>
    public IReadOnlyList<ModelCostAlternative> FindCheaperModels(TokenUsageForecast? tokens, ModelPricing? selected,
        IEnumerable<ModelPricing> candidates, WorkloadAssumptions assumptions, DateTimeOffset now, TimeSpan maxAge)
    {
        if (maxAge <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(maxAge));
        }

        if (selected is null || !IsFresh(selected, now, maxAge))
        {
            return [];
        }

        CostRange? baseline = ProviderCostCalculator.Calculate(tokens, selected, assumptions);
        if (baseline is null || baseline.P90 <= 0)
        {
            return [];
        }

        return candidates
            .Where(model => model.Provider == selected.Provider && model.Unit == selected.Unit && model.Mode == selected.Mode &&
                !string.IsNullOrWhiteSpace(model.ModelId) &&
                !string.Equals(model.ModelId, selected.ModelId, StringComparison.OrdinalIgnoreCase))
            .GroupBy(model => model.ModelId, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() == 1)
            .Select(group => group.First())
            .Where(model => IsFresh(model, now, maxAge))
            .Select(model => (Model: model, Cost: ProviderCostCalculator.Calculate(tokens, model, assumptions)))
            .Where(item => item.Cost is not null && item.Cost.P90 < baseline.P90)
            .OrderBy(item => item.Cost!.P90)
            .ThenBy(item => item.Model.ModelId, StringComparer.OrdinalIgnoreCase)
            .Take(3)
            .Select(item => new ModelCostAlternative(item.Model.ModelId, item.Cost!.P90,
                (baseline.P90 - item.Cost.P90) / baseline.P90 * 100m,
                "Lower catalog price only. Verify tool support, context window, output quality and task suitability before switching."))
            .ToArray();
    }

    private static bool IsFresh(ModelPricing pricing, DateTimeOffset now, TimeSpan maxAge) =>
        pricing.ObservedAt <= now && now - pricing.ObservedAt <= maxAge;
}
