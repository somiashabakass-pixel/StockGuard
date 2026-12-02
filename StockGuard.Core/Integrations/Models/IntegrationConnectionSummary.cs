namespace StockGuard.Core.Integrations.Models;

public sealed record IntegrationConnectionSummary(
    Guid ConnectionId,
    Guid OrganizationId,
    Guid StoreId,
    IntegrationProvider Provider,
    IntegrationConnectionStatus Status,
    string ExternalStoreDomain,
    string? ExternalStoreId,
    string? ExternalStoreName,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc,
    DateTime? ConnectedAtUtc,
    DateTime? LastVerifiedAtUtc,
    DateTime? DisconnectedAtUtc,
    string? LastFailureCode);
