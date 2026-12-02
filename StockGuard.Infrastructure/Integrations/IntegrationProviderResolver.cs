using StockGuard.Core.Integrations.Contracts;
using StockGuard.Core.Integrations.Models;

namespace StockGuard.Infrastructure.Integrations;

public sealed class IntegrationProviderResolver
    : IIntegrationProviderResolver
{
    private readonly IReadOnlyDictionary<
        IntegrationProvider,
        IIntegrationProvider> _providers;

    public IntegrationProviderResolver(
        IEnumerable<IIntegrationProvider> providers)
    {
        ArgumentNullException.ThrowIfNull(providers);

        var registeredProviders =
            new Dictionary<IntegrationProvider, IIntegrationProvider>();

        foreach (var provider in providers)
        {
            ArgumentNullException.ThrowIfNull(provider);

            var providerType = provider.Provider;

            if (!Enum.IsDefined(providerType))
            {
                throw new InvalidOperationException(
                    "An invalid integration provider was registered.");
            }

            if (!registeredProviders.TryAdd(
                    providerType,
                    provider))
            {
                throw new InvalidOperationException(
                    $"Duplicate integration provider: {providerType}.");
            }
        }

        _providers = registeredProviders;
    }

    public IIntegrationProvider Resolve(
        IntegrationProvider provider)
    {
        if (!Enum.IsDefined(provider))
        {
            throw new ArgumentOutOfRangeException(
                nameof(provider));
        }

        if (!_providers.TryGetValue(
                provider,
                out var implementation))
        {
            throw new NotSupportedException(
                $"Integration provider {provider} is not registered.");
        }

        return implementation;
    }
}
