namespace StockGuard.Core.Integrations.Models;

public enum IntegrationConnectionStatus
{
    PendingAuthorization = 1,
    Connected = 2,
    ReauthorizationRequired = 3,
    Disconnected = 4,
    Revoked = 5
}
