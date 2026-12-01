namespace StockGuard.Infrastructure.Data.Entities;

public sealed class FinancialLossCase
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid OrganizationId { get; set; }

    public Guid StoreId { get; set; }

    public Guid WarehouseId { get; set; }

    public string SKU { get; set; } = string.Empty;

    public string IncidentKey { get; set; } = string.Empty;

    public string CurrencyCode { get; set; } = string.Empty;

    public string Status { get; set; } = "Open";

    public decimal? PotentialLossAmount { get; set; }

    public decimal? ConfirmedLossAmount { get; set; }

    public decimal? RecoverableAmount { get; set; }

    public string? ConfirmationReference { get; set; }

    public Guid? ConfirmedByUserId { get; set; }

    public DateTime? ConfirmedAtUtc { get; set; }

    public DateTime FirstObservedAtUtc { get; set; }

    public DateTime LastObservedAtUtc { get; set; }

    public DateTime CreatedAtUtc { get; set; } =
        DateTime.UtcNow;

    public DateTime? ClosedAtUtc { get; set; }

    public Organization Organization { get; set; } = null!;

    public Store Store { get; set; } = null!;

    public Warehouse Warehouse { get; set; } = null!;

    public ApplicationUser? ConfirmedByUser { get; set; }
}
