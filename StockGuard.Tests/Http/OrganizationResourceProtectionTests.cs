using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using StockGuard.Infrastructure.Data.Entities;
using StockGuard.Tests.Integration;
using Xunit;

namespace StockGuard.Tests.Http;

public sealed class OrganizationResourceProtectionTests
    : IClassFixture<StockGuardApiFactory>
{
    private readonly StockGuardApiFactory _factory;

    public OrganizationResourceProtectionTests(
        StockGuardApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task ResourceManagementPreservesTenantIsolationAndAuditHistory()
    {
        _factory.VerifyDatabaseIsolation();

        await using var db = TestDatabase.CreateContext();

        var organization = new Organization
        {
            Name = "Resource Protection Test"
        };

        var foreignOrganization = new Organization
        {
            Name = "Foreign Protection Test"
        };

        var store = new Store
        {
            OrganizationId = organization.Id,
            Name = "Protected Store",
            ShopifyDomain = $"test-{Guid.NewGuid():N}.myshopify.com"
        };

        var warehouse = new Warehouse
        {
            OrganizationId = organization.Id,
            Name = "Protected Warehouse"
        };

        var foreignStore = new Store
        {
            OrganizationId = foreignOrganization.Id,
            Name = "Foreign Store",
            ShopifyDomain = $"test-{Guid.NewGuid():N}.myshopify.com"
        };

        var foreignWarehouse = new Warehouse
        {
            OrganizationId = foreignOrganization.Id,
            Name = "Foreign Warehouse"
        };

        var ids = new[]
        {
            organization.Id,
            foreignOrganization.Id
        };

        try
        {
            db.Organizations.AddRange(
                organization, foreignOrganization);

            db.Stores.AddRange(store, foreignStore);

            db.Warehouses.AddRange(
                warehouse, foreignWarehouse);

            await db.SaveChangesAsync();

            await using var owner =
                await AuthenticatedTestSession.CreateAsync(
                    _factory,
                    organization.Id,
                    OrganizationRole.Owner);

            await owner.RefreshAntiforgeryAsync();

            var route =
                $"/api/organizations/{organization.Id:D}";

            var storeRoute =
                $"{route}/stores/{store.Id:D}";

            var warehouseRoute =
                $"{route}/warehouses/{warehouse.Id:D}";

            var foreignStoreRoute =
                $"{route}/stores/{foreignStore.Id:D}";

            var foreignWarehouseRoute =
                $"{route}/warehouses/{foreignWarehouse.Id:D}";

            using var foreignStoreUpdate =
                await owner.Client.PutAsJsonAsync(
                    foreignStoreRoute,
                    new
                    {
                        name = "Forbidden Update",
                        shopifyDomain = store.ShopifyDomain
                    });

            Assert.Equal(
                HttpStatusCode.NotFound,
                foreignStoreUpdate.StatusCode);

            using var foreignWarehouseUpdate =
                await owner.Client.PutAsJsonAsync(
                    foreignWarehouseRoute,
                    new { name = "Forbidden Update" });

            Assert.Equal(
                HttpStatusCode.NotFound,
                foreignWarehouseUpdate.StatusCode);

            foreach (var foreignRoute in new[]
            {
                foreignStoreRoute,
                foreignWarehouseRoute
            })
            {
                using var deletion =
                    await owner.Client.DeleteAsync(foreignRoute);

                Assert.Equal(
                    HttpStatusCode.NotFound,
                    deletion.StatusCode);

                using var reactivation =
                    await owner.Client.PostAsync(
                        $"{foreignRoute}/reactivate", null);

                Assert.Equal(
                    HttpStatusCode.NotFound,
                    reactivation.StatusCode);
            }

            var persistedForeignStore = await db.Stores
                .AsNoTracking()
                .SingleAsync(x => x.Id == foreignStore.Id);

            Assert.True(persistedForeignStore.IsActive);
            Assert.Equal(
                foreignStore.Name,
                persistedForeignStore.Name);

            Assert.Equal(
                foreignStore.ShopifyDomain,
                persistedForeignStore.ShopifyDomain);

            var persistedForeignWarehouse = await db.Warehouses
                .AsNoTracking()
                .SingleAsync(x => x.Id == foreignWarehouse.Id);

            Assert.True(persistedForeignWarehouse.IsActive);

            Assert.Equal(
                foreignWarehouse.Name,
                persistedForeignWarehouse.Name);

            var auditRoute =
                $"{storeRoute}/warehouses/{warehouse.Id:D}/audits/save";

            var sku =
                $"PROTECTION-{Guid.NewGuid():N}".ToUpperInvariant();

            async Task<HttpResponseMessage> SaveAuditAsync()
            {
                using var request = new HttpRequestMessage(
                    HttpMethod.Post, auditRoute);

                request.Headers.Add(
                    "Idempotency-Key",
                    Guid.NewGuid().ToString("N"));

                request.Content = JsonContent.Create(new
                {
                    shopifyInventory = new[]
                    {
                        new { sku, quantity = 100 }
                    },
                    warehouseInventory = new[]
                    {
                        new { sku, quantity = 90 }
                    }
                });

                return await owner.Client.SendAsync(request);
            }

            using var initialAudit = await SaveAuditAsync();

            Assert.Equal(
                HttpStatusCode.OK,
                initialAudit.StatusCode);

            var body = await initialAudit.Content
                .ReadFromJsonAsync<JsonElement>();

            var auditId =
                body.GetProperty("auditId").GetGuid();

            Assert.NotEqual(Guid.Empty, auditId);

            using var storeDeactivated =
                await owner.Client.DeleteAsync(storeRoute);

            Assert.Equal(
                HttpStatusCode.NoContent,
                storeDeactivated.StatusCode);

            using var inactiveStoreAudit =
                await SaveAuditAsync();

            Assert.Equal(
                HttpStatusCode.Forbidden,
                inactiveStoreAudit.StatusCode);

            using var storeReactivated =
                await owner.Client.PostAsync(
                    $"{storeRoute}/reactivate", null);

            Assert.Equal(
                HttpStatusCode.NoContent,
                storeReactivated.StatusCode);

            using var warehouseDeactivated =
                await owner.Client.DeleteAsync(warehouseRoute);

            Assert.Equal(
                HttpStatusCode.NoContent,
                warehouseDeactivated.StatusCode);

            using var inactiveWarehouseAudit =
                await SaveAuditAsync();

            Assert.Equal(
                HttpStatusCode.Forbidden,
                inactiveWarehouseAudit.StatusCode);

            using var finalStoreDeactivation =
                await owner.Client.DeleteAsync(storeRoute);

            Assert.Equal(
                HttpStatusCode.NoContent,
                finalStoreDeactivation.StatusCode);

            var audits = await db.AuditRuns
                .AsNoTracking()
                .Where(x => x.OrganizationId == organization.Id)
                .ToListAsync();

            var historicalAudit = Assert.Single(audits);

            Assert.Equal(auditId, historicalAudit.Id);
            Assert.Equal(store.Id, historicalAudit.StoreId);
            Assert.Equal(warehouse.Id, historicalAudit.WarehouseId);
            Assert.Equal(10, historicalAudit.TotalUnitsDiscrepancy);

            var results = await db.AuditResults
                .AsNoTracking()
                .Where(x => x.AuditRunId == auditId)
                .ToListAsync();

            var result = Assert.Single(results);

            Assert.Equal(sku, result.SKU);
            Assert.Equal(100, result.ShopifyQuantity);
            Assert.Equal(90, result.WarehouseQuantity);
            Assert.Equal(10, result.Difference);

            var persistedStore = await db.Stores
                .AsNoTracking()
                .SingleAsync(x => x.Id == store.Id);

            var persistedWarehouse = await db.Warehouses
                .AsNoTracking()
                .SingleAsync(x => x.Id == warehouse.Id);

            Assert.False(persistedStore.IsActive);
            Assert.False(persistedWarehouse.IsActive);
        }
        finally
        {
            await using var cleanup =
                TestDatabase.CreateContext();

            await using var transaction =
                await cleanup.Database.BeginTransactionAsync();

            await cleanup.AuditRuns
                .Where(x => ids.Contains(x.OrganizationId))
                .ExecuteDeleteAsync();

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
