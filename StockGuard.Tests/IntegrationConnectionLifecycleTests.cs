using StockGuard.Core.Integrations.Models;
using Xunit;

namespace StockGuard.Tests;

public sealed class IntegrationConnectionLifecycleTests
{
    [Fact]
    public void ConnectionLifecycle_EnforcesAuthorization()
    {
        var pending =
            IntegrationConnectionStatus.PendingAuthorization;

        var connected =
            IntegrationConnectionStatus.Connected;

        var disconnected =
            IntegrationConnectionStatus.Disconnected;

        var revoked =
            IntegrationConnectionStatus.Revoked;

        var reauthorization =
            IntegrationConnectionStatus.ReauthorizationRequired;

        Assert.True(IntegrationConnectionLifecycle.CanTransition(
            pending, connected));

        Assert.True(IntegrationConnectionLifecycle.CanTransition(
            connected, disconnected));

        Assert.True(IntegrationConnectionLifecycle.CanTransition(
            connected, revoked));

        Assert.True(IntegrationConnectionLifecycle.CanTransition(
            connected, reauthorization));

        foreach (var status in new[]
        {
            disconnected, revoked, reauthorization
        })
        {
            Assert.False(
                IntegrationConnectionLifecycle.CanTransition(
                    status, connected));

            Assert.True(
                IntegrationConnectionLifecycle.CanTransition(
                    status, pending));
        }

        Assert.False(
            IntegrationConnectionLifecycle.CanTransition(
                (IntegrationConnectionStatus)999, connected));

        Assert.Throws<InvalidOperationException>(() =>
            IntegrationConnectionLifecycle.EnsureTransition(
                revoked, connected));
    }
}
