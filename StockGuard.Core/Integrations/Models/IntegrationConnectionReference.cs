namespace StockGuard.Core.Integrations.Models;

public sealed record IntegrationConnectionReference(
    Guid OrganizationId,
    Guid StoreId,
    Guid ConnectionId,
    IntegrationProvider Provider);
