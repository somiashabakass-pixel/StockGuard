using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using StockGuard.Infrastructure.Data.Entities;
using StockGuard.Tests.Integration;
using Xunit;

namespace StockGuard.Tests.Http;

public sealed class InventoryAnalyticsTests
    : IClassFixture<StockGuardApiFactory>
{
    private readonly StockGuardApiFactory _factory;

    public InventoryAnalyticsTests(
        StockGuardApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task Summary_ReturnsAccurateTenantScopedAnalytics()
    {
        _factory.VerifyDatabaseIsolation();

        await using var db = TestDatabase.CreateContext();

        Assert.Equal(
            "stockguard_test",
            db.Database.GetDbConnection().Database);

        var first = new Organization
        {
            Name = $"Analytics-A-{Guid.NewGuid():N}"
        };

        var second = new Organization
        {
            Name = $"Analytics-B-{Guid.NewGuid():N}"
        };

        var firstStore = new Store
        {
            OrganizationId = first.Id,
            Name = "First Store",
            ShopifyDomain = $"{Guid.NewGuid():N}.myshopify.com"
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
            Name = "First Warehouse"
        };

        var secondWarehouse = new Warehouse
        {
            OrganizationId = second.Id,
            Name = "Second Warehouse"
        };

        var now = DateTime.UtcNow;

        var older = new AuditRun
        {
            OrganizationId = first.Id,
            StoreId = firstStore.Id,
            WarehouseId = firstWarehouse.Id,
            StartedAtUtc = now.AddDays(-3),
            CompletedAtUtc = now.AddDays(-3).AddMinutes(1),
            Status = "Completed",
            TotalProducts = 100,
            MatchingProducts = 90,
            MismatchedProducts = 10,
            TotalUnitsDiscrepancy = 20
        };

        var latest = new AuditRun
        {
            OrganizationId = first.Id,
            StoreId = firstStore.Id,
            WarehouseId = firstWarehouse.Id,
            StartedAtUtc = now.AddDays(-1),
            CompletedAtUtc = now.AddDays(-1).AddMinutes(1),
            Status = "Completed",
            TotalProducts = 1000,
            MatchingProducts = 965,
            MismatchedProducts = 25,
            MissingProducts = 10,
            TotalUnitsDiscrepancy = 87
        };

        var pending = new AuditRun
        {
            OrganizationId = first.Id,
            StoreId = firstStore.Id,
            WarehouseId = firstWarehouse.Id,
            StartedAtUtc = now,
            Status = "Pending"
        };

        var foreign = new AuditRun
        {
            OrganizationId = second.Id,
            StoreId = secondStore.Id,
            WarehouseId = secondWarehouse.Id,
            StartedAtUtc = now.AddMinutes(-2),
            CompletedAtUtc = now.AddMinutes(-1),
            Status = "Completed",
            TotalProducts = 500,
            MatchingProducts = 500
        };

        db.Organizations.AddRange(first, second);
        db.Stores.AddRange(firstStore, secondStore);
        db.Warehouses.AddRange(
            firstWarehouse, secondWarehouse);

        db.AuditRuns.AddRange(
            older, latest, pending, foreign);

        await db.SaveChangesAsync();

        try
        {
            await using var session =
                await AuthenticatedTestSession.CreateAsync(
                    _factory,
                    first.Id,
                    OrganizationRole.Viewer);

            var route =
                $"/api/organizations/{first.Id:D}" +
                "/analytics/inventory/summary";

            var foreignRoute =
                $"/api/organizations/{second.Id:D}" +
                "/analytics/inventory/summary";

            async Task<JsonElement> ReadAsync(string url)
            {
                using var response =
                    await session.Client.GetAsync(url);

                Assert.Equal(
                    HttpStatusCode.OK,
                    response.StatusCode);

                Assert.True(
                    response.Headers.CacheControl?.NoStore
                    == true);

                using var document = JsonDocument.Parse(
                    await response.Content.ReadAsStringAsync());

                return document.RootElement.Clone();
            }

            var summary = await ReadAsync(route);

            Assert.True(
                summary.GetProperty("hasData").GetBoolean());

            var audit = summary.GetProperty("latestAudit");

            Assert.Equal(
                latest.Id,
                audit.GetProperty("auditId").GetGuid());

            Assert.Equal(
                1000,
                audit.GetProperty("totalProducts").GetInt32());

            Assert.Equal(
                965,
                audit.GetProperty("matchingProducts").GetInt32());

            Assert.Equal(
                25,
                audit.GetProperty("mismatchedProducts").GetInt32());

            Assert.Equal(
                10,
                audit.GetProperty("missingProducts").GetInt32());

            Assert.Equal(
                87L,
                audit.GetProperty("totalUnitsDiscrepancy")
                    .GetInt64());

            Assert.Equal(
                96.50m,
                audit.GetProperty("inventoryAccuracyPercentage")
                    .GetDecimal());

            var filtered = await ReadAsync(
                $"{route}?storeId={firstStore.Id:D}" +
                $"&warehouseId={firstWarehouse.Id:D}");

            Assert.Equal(
                latest.Id,
                filtered.GetProperty("latestAudit")
                    .GetProperty("auditId").GetGuid());

            var cutoff = Uri.EscapeDataString(
                now.AddDays(-2).ToString("O"));

            var historical = await ReadAsync(
                $"{route}?toUtcExclusive={cutoff}");

            Assert.Equal(
                older.Id,
                historical.GetProperty("latestAudit")
                    .GetProperty("auditId").GetGuid());

            foreach (var filter in new[]
            {
                $"storeId={secondStore.Id:D}",
                $"warehouseId={secondWarehouse.Id:D}"
            })
            {
                var empty = await ReadAsync(
                    $"{route}?{filter}");

                Assert.False(
                    empty.GetProperty("hasData").GetBoolean());

                Assert.Equal(
                    JsonValueKind.Null,
                    empty.GetProperty("latestAudit").ValueKind);
            }

            using var invalid = await session.Client.GetAsync(
                $"{route}?fromUtc={cutoff}" +
                $"&toUtcExclusive={cutoff}");

            Assert.Equal(
                HttpStatusCode.BadRequest,
                invalid.StatusCode);

            using var forbidden =
                await session.Client.GetAsync(foreignRoute);

            Assert.Equal(
                HttpStatusCode.Forbidden,
                forbidden.StatusCode);

            using var anonymous = _factory.CreateClient(
                new WebApplicationFactoryClientOptions
                {
                    BaseAddress = new Uri("https://localhost"),
                    AllowAutoRedirect = false,
                    HandleCookies = false
                });

            using var unauthorized =
                await anonymous.GetAsync(route);

            Assert.Equal(
                HttpStatusCode.Unauthorized,
                unauthorized.StatusCode);

            await db.OrganizationMemberships
                .Where(x =>
                    x.UserId == session.UserId &&
                    x.OrganizationId == first.Id)
                .ExecuteUpdateAsync(setters =>
                    setters.SetProperty(x => x.IsActive, false));

            using var revoked =
                await session.Client.GetAsync(route);

            Assert.Equal(
                HttpStatusCode.Forbidden,
                revoked.StatusCode);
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
