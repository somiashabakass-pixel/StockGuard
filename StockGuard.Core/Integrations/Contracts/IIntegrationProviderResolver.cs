using StockGuard.Core.Integrations.Models;

namespace StockGuard.Core.Integrations.Contracts;

public interface IIntegrationProviderResolver
{
    IIntegrationProvider Resolve(
        IntegrationProvider provider);
}
