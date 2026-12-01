namespace StockGuard.Core.Models.Analytics;

public sealed record InventoryAnalyticsSummary(
    Guid AuditId,
    Guid StoreId,
    Guid WarehouseId,
    DateTime StartedAtUtc,
    DateTime CompletedAtUtc,
    int TotalProducts,
    int MatchingProducts,
    int MismatchedProducts,
    int MissingProducts,
    long TotalUnitsDiscrepancy)
{
    public decimal? InventoryAccuracyPercentage =>
        TotalProducts == 0
            ? null
            : Math.Round(
                (decimal)MatchingProducts / TotalProducts * 100m,
                2,
                MidpointRounding.AwayFromZero);
}
