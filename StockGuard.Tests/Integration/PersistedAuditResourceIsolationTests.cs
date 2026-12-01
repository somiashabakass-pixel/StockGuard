using System.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using StockGuard.Core.Models;
using StockGuard.Core.Services;
using StockGuard.Infrastructure.Data;
using StockGuard.Infrastructure.Data.Entities;
using StockGuard.Tests.Http;
using Xunit;

namespace StockGuard.Tests.Integration;

public sealed class PersistedAuditResourceIsolationTests
    : IClassFixture<StockGuardApiFactory>
{
    private readonly StockGuardApiFactory _factory;

    public PersistedAuditResourceIsolationTests(
        StockGuardApiFactory factory)
    {
        _factory = factory;
    }

    [Theory]
    [InlineData("matching")]
    [InlineData("wrong-store")]
    [InlineData("wrong-warehouse")]
    [InlineData("wrong-both")]
    [InlineData("unknown-audit")]
    [InlineData("foreign-organization")]
    public async Task Retrieval_RequiresMatchingResourceScope(
        string scenario)
    {
        _factory.VerifyDatabaseIsolation();

        var options = TestDatabase.CreateOptions();

        await using var seed =
            new StockGuardDbContext(options);

        Assert.Equal(
            "stockguard_test",
            seed.Database.GetDbConnection().Database);

        var organization = new Organization
        {
            Name = $"Resource-Isolation-{Guid.NewGuid():N}"
        };

        var foreignOrganization = new Organization
        {
            Name = $"Foreign-Isolation-{Guid.NewGuid():N}"
        };

        var store = new Store
        {
            OrganizationId = organization.Id,
            Name = "Primary Store",
            ShopifyDomain =
                $"{Guid.NewGuid():N}.myshopify.com"
        };

        var otherStore = new Store
        {
            OrganizationId = organization.Id,
            Name = "Secondary Store",
            ShopifyDomain =
                $"{Guid.NewGuid():N}.myshopify.com"
        };

        var warehouse = new Warehouse
        {
            OrganizationId = organization.Id,
            Name = "Primary Warehouse"
        };

        var otherWarehouse = new Warehouse
        {
            OrganizationId = organization.Id,
            Name = "Secondary Warehouse"
        };

        try
        {
            seed.Organizations.AddRange(
                organization,
                foreignOrganization);

            seed.Stores.AddRange(store, otherStore);

            seed.Warehouses.AddRange(
                warehouse,
                otherWarehouse);

            await seed.SaveChangesAsync();

            var shopify = new List<InventoryRecord>
            {
                new()
                {
                    SKU = "ISOLATION-001",
                    Quantity = 100
                }
            };

            var inventory = new List<InventoryRecord>
            {
                new()
                {
                    SKU = "ISOLATION-001",
                    Quantity = 90
                }
            };

            var results = new InventoryAuditService()
                .CompareInventory(shopify, inventory);

            var risk = new InventoryRiskService()
                .CalculateRisk(results);

            var standalone =
                new AuditPersistenceService(options);

            var saved =
                await standalone.SaveAuditWithDetailsAsync(
                    organization.Id,
                    store.Id,
                    warehouse.Id,
                    DateTime.UtcNow,
                    results,
                    risk);

            await using var scope =
                _factory.Services.CreateAsyncScope();

            var db = scope.ServiceProvider
                .GetRequiredService<StockGuardDbContext>();

            var persistence = scope.ServiceProvider
                .GetRequiredService<AuditPersistenceService>();

            Assert.Equal(
                "stockguard_test",
                db.Database.GetDbConnection().Database);

            await using var transaction =
                await db.Database.BeginTransactionAsync(
                    IsolationLevel.ReadCommitted);

            var authorizedOrganization =
                scenario == "foreign-organization"
                    ? foreignOrganization.Id
                    : organization.Id;

            var authorizedStore =
                scenario is "wrong-store" or "wrong-both"
                    ? otherStore.Id
                    : store.Id;

            var authorizedWarehouse =
                scenario is "wrong-warehouse" or "wrong-both"
                    ? otherWarehouse.Id
                    : warehouse.Id;

            db.BindAuditAuthorization(
                transaction,
                Guid.NewGuid(),
                Guid.NewGuid(),
                authorizedOrganization,
                authorizedStore,
                authorizedWarehouse);

            Assert.True(
                db.HasAuditAuthorization(
                    authorizedOrganization,
                    authorizedStore,
                    authorizedWarehouse));

            if (scenario == "matching")
            {
                var snapshot =
                    await persistence.GetPersistedAuditAsync(
                        organization.Id,
                        saved.AuditId);

                Assert.NotNull(snapshot);
                Assert.Equal(saved.AuditId, snapshot.AuditId);
                Assert.Equal(10, snapshot.TotalUnitsDiscrepancy);

                var result = Assert.Single(snapshot.Results);

                Assert.Equal("ISOLATION-001", result.SKU);
                Assert.Equal(100, result.ShopifyQuantity);
                Assert.Equal(90, result.WarehouseQuantity);
            }
            else if (scenario == "unknown-audit")
            {
                var snapshot =
                    await persistence.GetPersistedAuditAsync(
                        organization.Id,
                        Guid.NewGuid());

                Assert.Null(snapshot);
            }
            else
            {
                var exception =
                    await Assert.ThrowsAsync<InvalidOperationException>(
                        () => persistence.GetPersistedAuditAsync(
                            organization.Id,
                            saved.AuditId));

                Assert.Equal(
                    "Shared audit persistence requires matching authorization.",
                    exception.Message);
            }

            Assert.Empty(db.ChangeTracker.Entries());

            Assert.Same(
                transaction,
                db.Database.CurrentTransaction);

            await transaction.RollbackAsync();

            await using var verification =
                new StockGuardDbContext(options);

            Assert.Equal(
                "stockguard_test",
                verification.Database.GetDbConnection().Database);

            Assert.Equal(
                1,
                await verification.AuditRuns.CountAsync(
                    x => x.OrganizationId == organization.Id));

            Assert.Equal(
                1,
                await verification.AuditResults.CountAsync(
                    x => x.AuditRunId == saved.AuditId));
        }
        finally
        {
            await using var cleanup =
                new StockGuardDbContext(options);

            Assert.Equal(
                "stockguard_test",
                cleanup.Database.GetDbConnection().Database);

            await using var transaction =
                await cleanup.Database.BeginTransactionAsync();

            await cleanup.AuditRuns
                .Where(x =>
                    x.OrganizationId == organization.Id)
                .ExecuteDeleteAsync();

            await cleanup.Stores
                .Where(x =>
                    x.OrganizationId == organization.Id)
                .ExecuteDeleteAsync();

            await cleanup.Warehouses
                .Where(x =>
                    x.OrganizationId == organization.Id)
                .ExecuteDeleteAsync();

            await cleanup.Organizations
                .Where(x =>
                    x.Id == organization.Id ||
                    x.Id == foreignOrganization.Id)
                .ExecuteDeleteAsync();

            await transaction.CommitAsync();
        }
    }
}
