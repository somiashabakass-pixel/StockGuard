using Microsoft.EntityFrameworkCore;
using StockGuard.Core.Integrations.Models;
using StockGuard.Infrastructure.Data.Entities;
using StockGuard.Infrastructure.Integrations;
using Xunit;

namespace StockGuard.Tests.Integration;

public sealed class IntegrationConnectionDatabaseTests
{
    [Fact]
    public async Task ConnectionInitialization_PreservesTenantIsolation()
    {
        await using var context = TestDatabase.CreateContext();

        await using var transaction =
            await context.Database.BeginTransactionAsync();

        var organization = new Organization
        {
            Name = "Integration Verification",
            IsActive = true
        };

        var otherOrganization = new Organization
        {
            Name = "Separate Organization",
            IsActive = true
        };

        context.Organizations.AddRange(
            organization, otherOrganization);

        await context.SaveChangesAsync();

        var store = new Store
        {
            OrganizationId = organization.Id,
            Name = "Integration Verification Store",
            ShopifyDomain =
                $"verification-{Guid.NewGuid():N}.myshopify.com",
            IsActive = true
        };

        context.Stores.Add(store);

        await context.SaveChangesAsync();

        var service = new IntegrationConnectionService(context);

        var connectionId = await service.CreatePendingAsync(
            organization.Id,
            store.Id,
            IntegrationProvider.Shopify);

        Assert.NotNull(connectionId);

        var repeatedId = await service.CreatePendingAsync(
            organization.Id,
            store.Id,
            IntegrationProvider.Shopify);

        Assert.Equal(connectionId, repeatedId);

        var summary = await service.GetAsync(
            organization.Id,
            store.Id,
            IntegrationProvider.Shopify);

        Assert.NotNull(summary);
        Assert.Equal(connectionId.Value, summary.ConnectionId);
        Assert.Equal(
            IntegrationConnectionStatus.PendingAuthorization,
            summary.Status);

        Assert.Equal(store.ShopifyDomain,
            summary.ExternalStoreDomain);

        Assert.Null(summary.ConnectedAtUtc);

        Assert.Null(await service.GetAsync(
            otherOrganization.Id,
            store.Id,
            IntegrationProvider.Shopify));

        Assert.Null(await service.CreatePendingAsync(
            otherOrganization.Id,
            store.Id,
            IntegrationProvider.Shopify));

        Assert.Equal(1, await context.IntegrationConnections
            .CountAsync(item =>
                item.OrganizationId == organization.Id &&
                item.StoreId == store.Id));

        store.IsActive = false;

        await context.SaveChangesAsync();

        Assert.Null(await service.GetAsync(
            organization.Id,
            store.Id,
            IntegrationProvider.Shopify));

        Assert.Null(await service.CreatePendingAsync(
            organization.Id,
            store.Id,
            IntegrationProvider.Shopify));

        await transaction.RollbackAsync();
    }

    [Fact]
    public async Task ConnectionInitialization_RequiresTransaction()
    {
        await using var context = TestDatabase.CreateContext();

        var service = new IntegrationConnectionService(context);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => service.CreatePendingAsync(
                Guid.NewGuid(),
                Guid.NewGuid(),
                IntegrationProvider.Shopify));
    }
}
