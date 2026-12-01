using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using StockGuard.Infrastructure.Data;
using StockGuard.Infrastructure.Data.Entities;
using StockGuard.Tests.Integration;
using Xunit;

namespace StockGuard.Tests.Http;

[Trait("Category", "Integration")]
public sealed class AuditTenantWriteIsolationTests
    : IClassFixture<StockGuardApiFactory>
{
    private readonly StockGuardApiFactory _factory;

    public AuditTenantWriteIsolationTests(
        StockGuardApiFactory factory)
    {
        _factory = factory;
        _factory.VerifyDatabaseIsolation();
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task AuditWrites_AndReplays_AreTenantIsolated(
        bool firstUsesJson,
        bool secondUsesJson)
    {
        await using var db = TestDatabase.CreateContext();

        Assert.Equal(
            "stockguard_test",
            db.Database.GetDbConnection().Database);

        var first = new Organization
        {
            Name = $"Write-A-{Guid.NewGuid():N}"
        };

        var second = new Organization
        {
            Name = $"Write-B-{Guid.NewGuid():N}"
        };

        var firstStore = new Store
        {
            OrganizationId = first.Id,
            Name = "First Store",
            ShopifyDomain =
                $"{Guid.NewGuid():N}.myshopify.com"
        };

        var secondStore = new Store
        {
            OrganizationId = second.Id,
            Name = "Second Store",
            ShopifyDomain =
                $"{Guid.NewGuid():N}.myshopify.com"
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

        var ids = new[] { first.Id, second.Id };

        string key = Guid.NewGuid().ToString("N");

        string firstSku =
            $"TENANT-A-{Guid.NewGuid():N}".ToUpperInvariant();

        string secondSku =
            $"TENANT-B-{Guid.NewGuid():N}".ToUpperInvariant();

        try
        {
            db.Organizations.AddRange(first, second);
            db.Stores.AddRange(firstStore, secondStore);
            db.Warehouses.AddRange(
                firstWarehouse, secondWarehouse);

            await db.SaveChangesAsync();

            await using var firstSession =
                await AuthenticatedTestSession.CreateAsync(
                    _factory, first.Id, OrganizationRole.Owner);

            await using var secondSession =
                await AuthenticatedTestSession.CreateAsync(
                    _factory, second.Id, OrganizationRole.Owner);

            await firstSession.RefreshAntiforgeryAsync();
            await secondSession.RefreshAntiforgeryAsync();

            async Task<HttpResponseMessage> SendAsync(
                HttpClient client,
                Guid organizationId,
                Guid storeId,
                Guid warehouseId,
                bool useJson,
                string sku,
                int quantity)
            {
                string operation = useJson ? "save" : "upload";

                string route =
                    $"/api/organizations/{organizationId:D}" +
                    $"/stores/{storeId:D}" +
                    $"/warehouses/{warehouseId:D}" +
                    $"/audits/{operation}";

                using var request = new HttpRequestMessage(
                    HttpMethod.Post, route);

                request.Headers.Add("Idempotency-Key", key);

                if (useJson)
                {
                    request.Content = JsonContent.Create(new
                    {
                        shopifyInventory = new[]
                        {
                            new { sku, quantity = 100 }
                        },
                        warehouseInventory = new[]
                        {
                            new { sku, quantity }
                        }
                    });
                }
                else
                {
                    var form = new MultipartFormDataContent();

                    form.Add(
                        new StringContent(
                            "SKU,Location,On hand (current)\n" +
                            $"{sku},Main Warehouse,100\n",
                            Encoding.UTF8,
                            "text/csv"),
                        "ShopifyFile",
                        "shopify.csv");

                    form.Add(
                        new StringContent(
                            "SKU,Quantity\n" +
                            $"{sku},{quantity}\n",
                            Encoding.UTF8,
                            "text/csv"),
                        "WarehouseFile",
                        "warehouse.csv");

                    request.Content = form;
                }

                return await client.SendAsync(request);
            }

            async Task AssertForbiddenAsync(
                HttpClient client,
                Guid organizationId,
                Guid storeId,
                Guid warehouseId,
                bool useJson)
            {
                using var response = await SendAsync(
                    client,
                    organizationId,
                    storeId,
                    warehouseId,
                    useJson,
                    firstSku,
                    90);

                Assert.Equal(
                    HttpStatusCode.Forbidden,
                    response.StatusCode);

                Assert.True(
                    response.Headers.CacheControl?.NoStore == true);
            }

            foreach (bool useJson in new[] { true, false })
            {
                await AssertForbiddenAsync(
                    firstSession.Client,
                    second.Id,
                    secondStore.Id,
                    secondWarehouse.Id,
                    useJson);

                await AssertForbiddenAsync(
                    firstSession.Client,
                    first.Id,
                    secondStore.Id,
                    firstWarehouse.Id,
                    useJson);

                await AssertForbiddenAsync(
                    firstSession.Client,
                    first.Id,
                    firstStore.Id,
                    secondWarehouse.Id,
                    useJson);

                await AssertForbiddenAsync(
                    secondSession.Client,
                    first.Id,
                    firstStore.Id,
                    firstWarehouse.Id,
                    useJson);
            }

            Assert.False(await db.AuditRuns
                .AsNoTracking()
                .AnyAsync(x => ids.Contains(x.OrganizationId)));

            using var firstResponse = await SendAsync(
                firstSession.Client,
                first.Id,
                firstStore.Id,
                firstWarehouse.Id,
                firstUsesJson,
                firstSku,
                90);

            using var secondResponse = await SendAsync(
                secondSession.Client,
                second.Id,
                secondStore.Id,
                secondWarehouse.Id,
                secondUsesJson,
                secondSku,
                70);

            Assert.Equal(
                HttpStatusCode.OK,
                firstResponse.StatusCode);

            Assert.Equal(
                HttpStatusCode.OK,
                secondResponse.StatusCode);

            Assert.True(
                firstResponse.Headers.CacheControl?.NoStore == true);

            Assert.True(
                secondResponse.Headers.CacheControl?.NoStore == true);

            var firstJson = JsonNode.Parse(
                await firstResponse.Content.ReadAsStringAsync())!;

            var secondJson = JsonNode.Parse(
                await secondResponse.Content.ReadAsStringAsync())!;

            Guid firstAuditId =
                firstJson["auditId"]!.GetValue<Guid>();

            Guid secondAuditId =
                secondJson["auditId"]!.GetValue<Guid>();

            Assert.NotEqual(Guid.Empty, firstAuditId);
            Assert.NotEqual(Guid.Empty, secondAuditId);
            Assert.NotEqual(firstAuditId, secondAuditId);

            Assert.Equal(
                10,
                firstJson["totalUnitsDiscrepancy"]!.GetValue<int>());

            Assert.Equal(
                30,
                secondJson["totalUnitsDiscrepancy"]!.GetValue<int>());

            Assert.Equal(
                firstSku,
                firstJson["results"]![0]!["sku"]!.GetValue<string>());

            Assert.Equal(
                secondSku,
                secondJson["results"]![0]!["sku"]!.GetValue<string>());

            using var firstReplay = await SendAsync(
                firstSession.Client,
                first.Id,
                firstStore.Id,
                firstWarehouse.Id,
                !firstUsesJson,
                firstSku,
                90);

            using var secondReplay = await SendAsync(
                secondSession.Client,
                second.Id,
                secondStore.Id,
                secondWarehouse.Id,
                !secondUsesJson,
                secondSku,
                70);

            Assert.Equal(
                HttpStatusCode.OK,
                firstReplay.StatusCode);

            Assert.Equal(
                HttpStatusCode.OK,
                secondReplay.StatusCode);

            Assert.True(JsonNode.DeepEquals(
                firstJson,
                JsonNode.Parse(
                    await firstReplay.Content.ReadAsStringAsync())));

            Assert.True(JsonNode.DeepEquals(
                secondJson,
                JsonNode.Parse(
                    await secondReplay.Content.ReadAsStringAsync())));

            foreach (bool useJson in new[] { true, false })
            {
                await AssertForbiddenAsync(
                    firstSession.Client,
                    second.Id,
                    secondStore.Id,
                    secondWarehouse.Id,
                    useJson);

                await AssertForbiddenAsync(
                    secondSession.Client,
                    first.Id,
                    firstStore.Id,
                    firstWarehouse.Id,
                    useJson);
            }

            using var conflict = await SendAsync(
                firstSession.Client,
                first.Id,
                firstStore.Id,
                firstWarehouse.Id,
                firstUsesJson,
                firstSku,
                80);

            Assert.Equal(
                HttpStatusCode.Conflict,
                conflict.StatusCode);

            var audits = await db.AuditRuns
                .AsNoTracking()
                .Where(x => ids.Contains(x.OrganizationId))
                .ToListAsync();

            Assert.Equal(2, audits.Count);

            var savedFirst = Assert.Single(
                audits, x => x.OrganizationId == first.Id);

            var savedSecond = Assert.Single(
                audits, x => x.OrganizationId == second.Id);

            Assert.Equal(firstAuditId, savedFirst.Id);
            Assert.Equal(secondAuditId, savedSecond.Id);

            Assert.Equal(firstStore.Id, savedFirst.StoreId);
            Assert.Equal(secondStore.Id, savedSecond.StoreId);

            Assert.Equal(firstWarehouse.Id, savedFirst.WarehouseId);
            Assert.Equal(secondWarehouse.Id, savedSecond.WarehouseId);

            Assert.Equal(key, savedFirst.IdempotencyKey);
            Assert.Equal(key, savedSecond.IdempotencyKey);

            Assert.Equal(10, savedFirst.TotalUnitsDiscrepancy);
            Assert.Equal(30, savedSecond.TotalUnitsDiscrepancy);

            var results = await db.AuditResults
                .AsNoTracking()
                .Where(x =>
                    x.AuditRunId == firstAuditId ||
                    x.AuditRunId == secondAuditId)
                .ToListAsync();

            Assert.Equal(2, results.Count);

            var firstResult = Assert.Single(
                results, x => x.AuditRunId == firstAuditId);

            var secondResult = Assert.Single(
                results, x => x.AuditRunId == secondAuditId);

            Assert.Equal(firstSku, firstResult.SKU);
            Assert.Equal(secondSku, secondResult.SKU);

            Assert.Equal(100, firstResult.ShopifyQuantity);
            Assert.Equal(100, secondResult.ShopifyQuantity);

            Assert.Equal(90, firstResult.WarehouseQuantity);
            Assert.Equal(70, secondResult.WarehouseQuantity);

            Assert.Equal(10, firstResult.Difference);
            Assert.Equal(30, secondResult.Difference);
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
