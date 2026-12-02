using StockGuard.Core.Integrations.Contracts;
using StockGuard.Core.Integrations.Models;
using StockGuard.Infrastructure.Integrations;
using Xunit;

namespace StockGuard.Tests;

public sealed class IntegrationProviderResolverTests
{
    private sealed class TestProvider : IIntegrationProvider
    {
        public IntegrationProvider Provider =>
            IntegrationProvider.Shopify;

        public Task<IntegrationConnectionVerification>
            VerifyConnectionAsync(
                IntegrationConnectionReference connection,
                CancellationToken cancellationToken = default)
        {
            throw new NotSupportedException();
        }
    }

    [Fact]
    public void Resolver_EnforcesProviderRegistration()
    {
        var provider = new TestProvider();

        var resolver = new IntegrationProviderResolver(
            new IIntegrationProvider[] { provider });

        Assert.Same(
            provider,
            resolver.Resolve(IntegrationProvider.Shopify));

        var emptyResolver = new IntegrationProviderResolver(
            Array.Empty<IIntegrationProvider>());

        Assert.NotNull(Record.Exception(() =>
            emptyResolver.Resolve(IntegrationProvider.Shopify)));

        Assert.NotNull(Record.Exception(() =>
            resolver.Resolve((IntegrationProvider)999)));

        Assert.NotNull(Record.Exception(() =>
            new IntegrationProviderResolver(
                new IIntegrationProvider[]
                {
                    provider,
                    new TestProvider()
                })));
    }
}
