namespace StockGuard.Core.Models.Analytics;

public sealed record InventoryPairPerformance(
    Guid AuditId,
    Guid StoreId,
    string StoreName,
    Guid WarehouseId,
    string WarehouseName,
    DateTime CompletedAtUtc,
    long TotalProductComparisons,
    long MatchingProductComparisons,
    long MismatchedProductComparisons,
    long MissingProductComparisons,
    long TotalUnitsDiscrepancy)
{
    public decimal? InventoryAccuracyPercentage =>
        TotalProductComparisons == 0
            ? null
            : Math.Round(
                (decimal)MatchingProductComparisons /
                TotalProductComparisons * 100m,
                2,
                MidpointRounding.AwayFromZero);
}
