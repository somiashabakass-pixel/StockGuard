using StockGuard.Core.Integrations.Models;

namespace StockGuard.Infrastructure.Data.Entities;

public sealed class IntegrationConnection
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid OrganizationId { get; set; }

    public Guid StoreId { get; set; }

    public IntegrationProvider Provider { get; set; }

    public IntegrationConnectionStatus Status { get; set; } =
        IntegrationConnectionStatus.PendingAuthorization;

    public string ExternalStoreDomain { get; set; } =
        string.Empty;

    public string? ExternalStoreId { get; set; }

    public string? ExternalStoreName { get; set; }

    public DateTime CreatedAtUtc { get; set; } =
        DateTime.UtcNow;

    public DateTime UpdatedAtUtc { get; set; } =
        DateTime.UtcNow;

    public DateTime? ConnectedAtUtc { get; set; }

    public DateTime? LastVerifiedAtUtc { get; set; }

    public DateTime? DisconnectedAtUtc { get; set; }

    public string? LastFailureCode { get; set; }

    public Guid ConcurrencyToken { get; set; } =
        Guid.NewGuid();

    public Organization Organization { get; set; } =
        null!;

    public Store Store { get; set; } =
        null!;
}
