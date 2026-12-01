namespace StockGuard.Infrastructure.Data.Entities;

public sealed class InventoryValuation
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid OrganizationId { get; set; }

    public Guid StoreId { get; set; }

    public string SKU { get; set; } = string.Empty;

    public decimal UnitCost { get; set; }

    public string CurrencyCode { get; set; } = string.Empty;

    public string Source { get; set; } = string.Empty;

    public string? SourceReference { get; set; }

    public DateTime EffectiveFromUtc { get; set; }

    public DateTime RecordedAtUtc { get; set; } =
        DateTime.UtcNow;

    public Organization Organization { get; set; } = null!;

    public Store Store { get; set; } = null!;
}
