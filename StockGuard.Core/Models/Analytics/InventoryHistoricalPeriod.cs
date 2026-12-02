namespace StockGuard.Core.Models.Analytics;

public sealed record InventoryHistoricalPeriod(
    DateTime PeriodStartUtc,
    long CompletedAuditCount,
    long TotalProductComparisons,
    long MatchingProductComparisons,
    long MismatchedProductComparisons,
    long MissingProductComparisons,
    long TotalUnitsDiscrepancy)
{
    public decimal? InventoryAccuracyPercentage =>
        CalculatePercentage(MatchingProductComparisons);

    public decimal? MismatchPercentage =>
        CalculatePercentage(MismatchedProductComparisons);

    public decimal? MissingProductPercentage =>
        CalculatePercentage(MissingProductComparisons);

    private decimal? CalculatePercentage(long count)
    {
        if (TotalProductComparisons <= 0)
        {
            return null;
        }

        return Math.Round(
            (decimal)count / TotalProductComparisons * 100m,
            2,
            MidpointRounding.AwayFromZero);
    }
}
