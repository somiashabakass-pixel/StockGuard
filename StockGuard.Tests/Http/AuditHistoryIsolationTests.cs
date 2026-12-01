using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using StockGuard.Infrastructure.Data.Entities;
using StockGuard.Tests.Integration;
using Xunit;

namespace StockGuard.Tests.Http;

public sealed class AuditHistoryIsolationTests
    : IClassFixture<StockGuardApiFactory>
{
    private readonly StockGuardApiFactory _factory;

    public AuditHistoryIsolationTests(
        StockGuardApiFactory factory)
    {
        _factory = factory;
    }

    [Theory]
    [InlineData(OrganizationRole.Owner)]
    [InlineData(OrganizationRole.Admin)]
    [InlineData(OrganizationRole.Analyst)]
    [InlineData(OrganizationRole.Viewer)]
    public async Task AuditReports_AreIsolatedByOrganization(
        OrganizationRole role)
    {
        _factory.VerifyDatabaseIsolation();

        await using var db = TestDatabase.CreateContext();

        Assert.Equal(
            "stockguard_test",
            db.Database.GetDbConnection().Database);

        var first = new Organization
        {
            Name = $"Isolation-A-{Guid.NewGuid():N}"
        };

        var second = new Organization
        {
            Name = $"Isolation-B-{Guid.NewGuid():N}"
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

        var firstAudit = new AuditRun
        {
            OrganizationId = first.Id,
            StoreId = firstStore.Id,
            WarehouseId = firstWarehouse.Id,
            Status = "Completed",
            CompletedAtUtc = DateTime.UtcNow,
            TotalProducts = 1,
            MatchingProducts = 1
        };

        var secondAudit = new AuditRun
        {
            OrganizationId = second.Id,
            StoreId = secondStore.Id,
            WarehouseId = secondWarehouse.Id,
            Status = "Completed",
            CompletedAtUtc = DateTime.UtcNow,
            TotalProducts = 1,
            MatchingProducts = 1
        };

        var firstSku = $"PRIVATE-A-{Guid.NewGuid():N}";
        var secondSku = $"PRIVATE-B-{Guid.NewGuid():N}";

        db.Organizations.AddRange(first, second);
        db.Stores.AddRange(firstStore, secondStore);
        db.Warehouses.AddRange(firstWarehouse, secondWarehouse);
        db.AuditRuns.AddRange(firstAudit, secondAudit);

        db.AuditResults.AddRange(
            new AuditResultEntity
            {
                AuditRunId = firstAudit.Id,
                SKU = firstSku,
                ShopifyQuantity = 10,
                WarehouseQuantity = 10,
                Difference = 0,
                Status = "Match",
                Severity = "None"
            },
            new AuditResultEntity
            {
                AuditRunId = secondAudit.Id,
                SKU = secondSku,
                ShopifyQuantity = 20,
                WarehouseQuantity = 20,
                Difference = 0,
                Status = "Match",
                Severity = "None"
            });

        await db.SaveChangesAsync();

        try
        {
            await using var session =
                await AuthenticatedTestSession.CreateAsync(
                    _factory, first.Id, role);

            await using var secondSession =
                await AuthenticatedTestSession.CreateAsync(
                    _factory, second.Id, role);

            var firstRoute =
                $"/api/organizations/{first.Id:D}/audits/history";

            var secondRoute =
                $"/api/organizations/{second.Id:D}/audits/history";

            async Task CheckAsync(
                HttpClient client,
                string route,
                HttpStatusCode expected,
                bool checkCache = true)
            {
                using var response =
                    await client.GetAsync(route);

                Assert.Equal(expected, response.StatusCode);

                if (checkCache)
                {
                    Assert.True(
                        response.Headers.CacheControl?.NoStore
                        == true);
                }
            }

            async Task CheckOwnDataAsync(
                HttpClient client,
                string route,
                Guid auditId,
                string sku)
            {
                using var history = await client.GetAsync(route);

                Assert.Equal(
                    HttpStatusCode.OK,
                    history.StatusCode);

                Assert.True(
                    history.Headers.CacheControl?.NoStore == true);

                using var historyJson = JsonDocument.Parse(
                    await history.Content.ReadAsStringAsync());

                var audit = Assert.Single(
                    historyJson.RootElement.EnumerateArray());

                Assert.Equal(
                    auditId,
                    audit.GetProperty("auditId").GetGuid());

                using var results = await client.GetAsync(
                    $"{route}/{auditId:D}/results");

                Assert.Equal(
                    HttpStatusCode.OK,
                    results.StatusCode);

                Assert.True(
                    results.Headers.CacheControl?.NoStore == true);

                using var resultsJson = JsonDocument.Parse(
                    await results.Content.ReadAsStringAsync());

                var item = Assert.Single(
                    resultsJson.RootElement.EnumerateArray());

                Assert.Equal(
                    sku,
                    item.GetProperty("sku").GetString());
            }

            // Both customers can access their own reports.

            await CheckOwnDataAsync(
                session.Client,
                firstRoute,
                firstAudit.Id,
                firstSku);

            await CheckOwnDataAsync(
                secondSession.Client,
                secondRoute,
                secondAudit.Id,
                secondSku);

            // Direct access to another organization is forbidden.

            await CheckAsync(
                session.Client,
                secondRoute,
                HttpStatusCode.Forbidden);

            await CheckAsync(
                session.Client,
                $"{secondRoute}/{secondAudit.Id:D}/results",
                HttpStatusCode.Forbidden);

            await CheckAsync(
                secondSession.Client,
                firstRoute,
                HttpStatusCode.Forbidden);

            // Foreign audit IDs cannot bypass organization isolation.

            await CheckAsync(
                session.Client,
                $"{firstRoute}/{secondAudit.Id:D}/results",
                HttpStatusCode.NotFound);

            await CheckAsync(
                secondSession.Client,
                $"{secondRoute}/{firstAudit.Id:D}/results",
                HttpStatusCode.NotFound);

            // Anonymous requests cannot access either endpoint.

            using var anonymous = _factory.CreateClient(
                new WebApplicationFactoryClientOptions
                {
                    BaseAddress = new Uri("https://localhost"),
                    AllowAutoRedirect = false,
                    HandleCookies = false
                });

            await CheckAsync(
                anonymous,
                firstRoute,
                HttpStatusCode.Unauthorized);

            await CheckAsync(
                anonymous,
                $"{firstRoute}/{firstAudit.Id:D}/results",
                HttpStatusCode.Unauthorized);

            // Forged headers cannot change the authorized tenant.

            session.Client.DefaultRequestHeaders
                .TryAddWithoutValidation(
                    "X-Organization-Id",
                    second.Id.ToString("D"));

            session.Client.DefaultRequestHeaders
                .TryAddWithoutValidation("X-Role", "Owner");

            await CheckOwnDataAsync(
                session.Client,
                firstRoute,
                firstAudit.Id,
                firstSku);

            await CheckAsync(
                session.Client,
                secondRoute,
                HttpStatusCode.Forbidden);

            session.Client.DefaultRequestHeaders
                .Remove("X-Organization-Id");

            session.Client.DefaultRequestHeaders
                .Remove("X-Role");

            // Cross-site requests are rejected.

            session.Client.DefaultRequestHeaders
                .Remove("Sec-Fetch-Site");

            session.Client.DefaultRequestHeaders
                .TryAddWithoutValidation(
                    "Sec-Fetch-Site", "cross-site");

            await CheckAsync(
                session.Client,
                firstRoute,
                HttpStatusCode.Forbidden);

            await CheckAsync(
                session.Client,
                $"{firstRoute}/{firstAudit.Id:D}/results",
                HttpStatusCode.Forbidden);

            session.Client.DefaultRequestHeaders
                .Remove("Sec-Fetch-Site");

            session.Client.DefaultRequestHeaders
                .TryAddWithoutValidation(
                    "Sec-Fetch-Site", "same-origin");

            // Legacy routes must no longer exist.

            await CheckAsync(
                session.Client,
                "/api/audits/history",
                HttpStatusCode.NotFound,
                false);

            await CheckAsync(
                session.Client,
                $"/api/audits/history/{firstAudit.Id:D}/results",
                HttpStatusCode.NotFound,
                false);

            // Revoked membership immediately blocks future requests.

            await db.OrganizationMemberships
                .Where(x =>
                    x.UserId == session.UserId &&
                    x.OrganizationId == first.Id)
                .ExecuteUpdateAsync(setters =>
                    setters.SetProperty(x => x.IsActive, false));

            await CheckAsync(
                session.Client,
                firstRoute,
                HttpStatusCode.Forbidden);

            await CheckAsync(
                session.Client,
                $"{firstRoute}/{firstAudit.Id:D}/results",
                HttpStatusCode.Forbidden);

            // Revoking one customer does not affect another.

            await CheckOwnDataAsync(
                secondSession.Client,
                secondRoute,
                secondAudit.Id,
                secondSku);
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
