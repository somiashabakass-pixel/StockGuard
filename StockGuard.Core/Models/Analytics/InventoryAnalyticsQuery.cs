namespace StockGuard.Core.Models.Analytics;

public sealed record InventoryAnalyticsQuery(
    Guid OrganizationId,
    Guid? StoreId = null,
    Guid? WarehouseId = null,
    DateTime? FromUtc = null,
    DateTime? ToUtcExclusive = null)
{
    public void Validate()
    {
        if (OrganizationId == Guid.Empty)
        {
            throw new ArgumentException(
                "Organization identifier is required.",
                nameof(OrganizationId));
        }

        if (StoreId == Guid.Empty)
        {
            throw new ArgumentException(
                "Store identifier cannot be empty.",
                nameof(StoreId));
        }

        if (WarehouseId == Guid.Empty)
        {
            throw new ArgumentException(
                "Warehouse identifier cannot be empty.",
                nameof(WarehouseId));
        }

        if (FromUtc.HasValue &&
            FromUtc.Value.Kind != DateTimeKind.Utc)
        {
            throw new ArgumentException(
                "Start date must be in UTC.",
                nameof(FromUtc));
        }

        if (ToUtcExclusive.HasValue &&
            ToUtcExclusive.Value.Kind != DateTimeKind.Utc)
        {
            throw new ArgumentException(
                "End date must be in UTC.",
                nameof(ToUtcExclusive));
        }

        if (FromUtc.HasValue &&
            ToUtcExclusive.HasValue &&
            FromUtc.Value >= ToUtcExclusive.Value)
        {
            throw new ArgumentException(
                "End date must be later than start date.",
                nameof(ToUtcExclusive));
        }
    }
}
