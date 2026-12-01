namespace StockGuard.Core.Models.Analytics;

public sealed record InventorySeveritySummary(
    long HighRiskCount,
    long MediumRiskCount,
    long LowRiskCount,
    long MissingCount,
    long MatchingCount,
    long UnclassifiedCount)
{
    public long TotalResultCount =>
        checked(
            HighRiskCount +
            MediumRiskCount +
            LowRiskCount +
            MissingCount +
            MatchingCount +
            UnclassifiedCount);

    public bool HasData => TotalResultCount > 0;
}
