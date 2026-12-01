namespace StockGuard.Core.Models.Analytics;

public sealed record ConsolidatedInventoryAnalyticsSummary(
    long AuditedStoreCount,
    long AuditedWarehouseCount,
    long AuditedStoreWarehousePairCount,
    long TotalProductComparisons,
    long MatchingProductComparisons,
    long MismatchedProductComparisons,
    long MissingProductComparisons,
    long TotalUnitsDiscrepancy,
    DateTime? OldestSelectedAuditCompletedAtUtc,
    DateTime? LatestSelectedAuditCompletedAtUtc)
{
    public bool HasData =>
        AuditedStoreWarehousePairCount > 0;

    public decimal? InventoryAccuracyPercentage =>
        TotalProductComparisons == 0
            ? null
            : Math.Round(
                (decimal)MatchingProductComparisons /
                TotalProductComparisons * 100m,
                2,
                MidpointRounding.AwayFromZero);

    public decimal? MismatchPercentage =>
        TotalProductComparisons == 0
            ? null
            : Math.Round(
                (decimal)MismatchedProductComparisons /
                TotalProductComparisons * 100m,
                2,
                MidpointRounding.AwayFromZero);

    public decimal? MissingProductPercentage =>
        TotalProductComparisons == 0
            ? null
            : Math.Round(
                (decimal)MissingProductComparisons /
                TotalProductComparisons * 100m,
                2,
                MidpointRounding.AwayFromZero);
}
