namespace StockGuard.Infrastructure.Data.Entities;

public sealed class FinancialExposure
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid OrganizationId { get; set; }

    public Guid StoreId { get; set; }

    public Guid WarehouseId { get; set; }

    public Guid AuditRunId { get; set; }

    public Guid AuditResultId { get; set; }

    public Guid? InventoryValuationId { get; set; }

    public Guid? FinancialLossCaseId { get; set; }

    public string SKU { get; set; } = string.Empty;

    public long DiscrepancyUnits { get; set; }

    public string ExposureType { get; set; } = string.Empty;

    public decimal? UnitCostSnapshot { get; set; }

    public string? CurrencyCode { get; set; }

    public decimal? EstimatedExposureAmount { get; set; }

    public DateTime ObservedAtUtc { get; set; }

    public DateTime CreatedAtUtc { get; set; } =
        DateTime.UtcNow;

    public Organization Organization { get; set; } = null!;

    public Store Store { get; set; } = null!;

    public Warehouse Warehouse { get; set; } = null!;

    public AuditRun AuditRun { get; set; } = null!;

    public AuditResultEntity AuditResult { get; set; } = null!;

    public InventoryValuation? InventoryValuation { get; set; }

    public FinancialLossCase? FinancialLossCase { get; set; }
}
