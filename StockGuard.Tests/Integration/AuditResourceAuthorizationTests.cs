using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using StockGuard.Api.Services.Authorization;
using StockGuard.Infrastructure.Data.Entities;
using StockGuard.Tests.Http;
using Xunit;

namespace StockGuard.Tests.Integration;

public sealed class AuditResourceAuthorizationTests
    : IClassFixture<StockGuardApiFactory>
{
    private readonly StockGuardApiFactory _factory;

    public AuditResourceAuthorizationTests(
        StockGuardApiFactory factory)
    {
        _factory = factory;
    }

    [Theory]
    [InlineData("owner", true)]
    [InlineData("admin", true)]
    [InlineData("analyst", true)]
    [InlineData("viewer", false)]
    [InlineData("foreign-store", false)]
    [InlineData("foreign-warehouse", false)]
    [InlineData("foreign-both", false)]
    [InlineData("inactive-store", false)]
    [InlineData("inactive-warehouse", false)]
    [InlineData("inactive-organization", false)]
    [InlineData("unknown-store", false)]
    [InlineData("unknown-warehouse", false)]
    [InlineData("empty-store", false)]
    [InlineData("empty-warehouse", false)]
    public async Task AuditResources_RequireAuthorizedOwnership(
        string scenario,
        bool expected)
    {
        _factory.VerifyDatabaseIsolation();

        await using var db = TestDatabase.CreateContext();

        Assert.Equal(
            "stockguard_test",
            db.Database.GetDbConnection().Database);

        var first = new Organization
        {
            Name = $"Resource-A-{Guid.NewGuid():N}"
        };

        var second = new Organization
        {
            Name = $"Resource-B-{Guid.NewGuid():N}"
        };

        var firstStore = new Store
        {
            OrganizationId = first.Id,
            Name = "First Store",
            ShopifyDomain = $"{Guid.NewGuid():N}.myshopify.com",
            IsActive = scenario != "inactive-store"
        };

        var secondStore = new Store
        {
            OrganizationId = second.Id,
            Name = "Second Store",
            ShopifyDomain = $"{Guid.NewGuid():N}.myshopify.com"
        };

        var firstWarehouse = new Warehouse
        {
            OrganizationId = first.Id,
            Name = "First Warehouse",
            IsActive = scenario != "inactive-warehouse"
        };

        var secondWarehouse = new Warehouse
        {
            OrganizationId = second.Id,
            Name = "Second Warehouse"
        };

        first.IsActive =
            scenario != "inactive-organization";

        db.Organizations.AddRange(first, second);
        db.Stores.AddRange(firstStore, secondStore);
        db.Warehouses.AddRange(
            firstWarehouse, secondWarehouse);

        await db.SaveChangesAsync();

        try
        {
            var role = scenario switch
            {
                "admin" => OrganizationRole.Admin,
                "analyst" => OrganizationRole.Analyst,
                "viewer" => OrganizationRole.Viewer,
                _ => OrganizationRole.Owner
            };

            var context = new VerifiedOrganizationContext(
                Guid.NewGuid(),
                first.Id,
                role);

            var storeId = scenario switch
            {
                "foreign-store" => secondStore.Id,
                "foreign-both" => secondStore.Id,
                "unknown-store" => Guid.NewGuid(),
                "empty-store" => Guid.Empty,
                _ => firstStore.Id
            };

            var warehouseId = scenario switch
            {
                "foreign-warehouse" => secondWarehouse.Id,
                "foreign-both" => secondWarehouse.Id,
                "unknown-warehouse" => Guid.NewGuid(),
                "empty-warehouse" => Guid.Empty,
                _ => firstWarehouse.Id
            };

            await using var scope =
                _factory.Services.CreateAsyncScope();

            var service = scope.ServiceProvider
                .GetRequiredService<
                    AuditResourceAuthorizationService>();

            var authorized = await service.CanRunAuditAsync(
                context,
                storeId,
                warehouseId);

            Assert.Equal(expected, authorized);
        }
        finally
        {
            await using var cleanup =
                TestDatabase.CreateContext();

            Assert.Equal(
                "stockguard_test",
                cleanup.Database.GetDbConnection().Database);

            await using var transaction =
                await cleanup.Database.BeginTransactionAsync();

            var ids = new[] { first.Id, second.Id };

            await cleanup.Stores
                .Where(x => ids.Contains(x.OrganizationId))
                .ExecuteDeleteAsync();

            await cleanup.Warehouses
                .Where(x => ids.Contains(x.OrganizationId))
                .ExecuteDeleteAsync();

            await cleanup.Organizations
                .Where(x => ids.Contains(x.Id))
                .ExecuteDeleteAsync();

            await transaction.CommitAsync();
        }
    }
}
