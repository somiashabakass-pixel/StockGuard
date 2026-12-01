namespace StockGuard.Infrastructure.Data.Entities;

public sealed class FinancialRecoveryTransaction
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid OrganizationId { get; set; }

    public Guid FinancialLossCaseId { get; set; }

    public decimal Amount { get; set; }

    public string CurrencyCode { get; set; } = string.Empty;

    public string RecoveryType { get; set; } = string.Empty;

    public string Source { get; set; } = string.Empty;

    public string TransactionReference { get; set; } =
        string.Empty;

    public string? EvidenceReference { get; set; }

    public DateTime RecoveredAtUtc { get; set; }

    public DateTime RecordedAtUtc { get; set; } =
        DateTime.UtcNow;

    public Guid RecordedByUserId { get; set; }

    public Guid? VerifiedByUserId { get; set; }

    public DateTime? VerifiedAtUtc { get; set; }

    public Organization Organization { get; set; } = null!;

    public FinancialLossCase FinancialLossCase { get; set; } =
        null!;

    public ApplicationUser RecordedByUser { get; set; } =
        null!;

    public ApplicationUser? VerifiedByUser { get; set; }
}
