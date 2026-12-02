using StockGuard.Core.Integrations.Models;

namespace StockGuard.Core.Integrations.Contracts;

public interface IIntegrationProvider
{
    IntegrationProvider Provider { get; }

    Task<IntegrationConnectionVerification> VerifyConnectionAsync(
        IntegrationConnectionReference connection,
        CancellationToken cancellationToken = default);
}
