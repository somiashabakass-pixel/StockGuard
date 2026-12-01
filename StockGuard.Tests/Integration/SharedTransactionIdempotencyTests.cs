using System.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using StockGuard.Core.Models;
using StockGuard.Core.Services;
using StockGuard.Infrastructure.Data;
using StockGuard.Infrastructure.Data.Entities;
using Xunit;

namespace StockGuard.Tests.Integration;

public sealed class SharedTransactionIdempotencyTests
{
    [Theory]
    [InlineData("identical")]
    [InlineData("conflicting")]
    [InlineData("rollback")]
    public async Task ConcurrentWrites_PreserveDatabaseIntegrity(
        string scenario)
    {
        var options = TestDatabase.CreateOptions();

        await using var seed =
            new StockGuardDbContext(options);

        Assert.Equal(
            "stockguard_test",
            seed.Database.GetDbConnection().Database);

        var organization = new Organization
        {
            Name = $"Concurrent-{Guid.NewGuid():N}"
        };

        var store = new Store
        {
            OrganizationId = organization.Id,
            Name = "Concurrent Store",
            ShopifyDomain =
                $"{Guid.NewGuid():N}.myshopify.com"
        };

        var warehouse = new Warehouse
        {
            OrganizationId = organization.Id,
            Name = "Concurrent Warehouse"
        };

        try
        {
            seed.Organizations.Add(organization);
            seed.Stores.Add(store);
            seed.Warehouses.Add(warehouse);

            await seed.SaveChangesAsync();

            var shopify = new List<InventoryRecord>
            {
                new()
                {
                    SKU = "CONCURRENT-001",
                    Quantity = 100
                },
                new()
                {
                    SKU = "CONCURRENT-002",
                    Quantity = 50
                }
            };

            var inventory = new List<InventoryRecord>
            {
                new()
                {
                    SKU = "CONCURRENT-001",
                    Quantity = 90
                },
                new()
                {
                    SKU = "CONCURRENT-002",
                    Quantity = 50
                }
            };

            var alternativeInventory =
                new List<InventoryRecord>
                {
                    new()
                    {
                        SKU = "CONCURRENT-001",
                        Quantity = 80
                    },
                    new()
                    {
                        SKU = "CONCURRENT-002",
                        Quantity = 50
                    }
                };

            var engine = new InventoryAuditService();
            var riskEngine = new InventoryRiskService();

            var firstResults =
                engine.CompareInventory(
                    shopify,
                    inventory);

            var secondInventory =
                scenario == "conflicting"
                    ? alternativeInventory
                    : inventory;

            var secondResults =
                engine.CompareInventory(
                    shopify,
                    secondInventory);

            var firstRisk =
                riskEngine.CalculateRisk(firstResults);

            var secondRisk =
                riskEngine.CalculateRisk(secondResults);

            var key = Guid.NewGuid().ToString("N");

            var firstHash =
                AuditRequestHashService.ComputeHash(
                    organization.Id,
                    store.Id,
                    warehouse.Id,
                    shopify,
                    inventory);

            var secondHash =
                AuditRequestHashService.ComputeHash(
                    organization.Id,
                    store.Id,
                    warehouse.Id,
                    shopify,
                    secondInventory);

            Guid expectedAuditId;

            await using (var first =
                new StockGuardDbContext(options))
            await using (var second =
                new StockGuardDbContext(options))
            await using (var observer =
                new StockGuardDbContext(options))
            {
                using var timeout =
                    new CancellationTokenSource(
                        TimeSpan.FromSeconds(30));

                var ct = timeout.Token;

                await first.Database.OpenConnectionAsync(ct);
                await second.Database.OpenConnectionAsync(ct);
                await observer.Database.OpenConnectionAsync(ct);

                var firstConnection =
                    (NpgsqlConnection)
                    first.Database.GetDbConnection();

                var secondConnection =
                    (NpgsqlConnection)
                    second.Database.GetDbConnection();

                var observerConnection =
                    (NpgsqlConnection)
                    observer.Database.GetDbConnection();

                Assert.Equal(
                    "stockguard_test",
                    firstConnection.Database);

                Assert.Equal(
                    "stockguard_test",
                    secondConnection.Database);

                Assert.Equal(
                    "stockguard_test",
                    observerConnection.Database);

                Assert.NotEqual(
                    firstConnection.ProcessID,
                    secondConnection.ProcessID);

                await using var firstTransaction =
                    await first.Database.BeginTransactionAsync(
                        IsolationLevel.ReadCommitted,
                        ct);

                await using var secondTransaction =
                    await second.Database.BeginTransactionAsync(
                        IsolationLevel.ReadCommitted,
                        ct);

                var userId = Guid.NewGuid();
                var sessionId = Guid.NewGuid();

                first.BindAuditAuthorization(
                    firstTransaction,
                    userId,
                    sessionId,
                    organization.Id,
                    store.Id,
                    warehouse.Id);

                second.BindAuditAuthorization(
                    secondTransaction,
                    userId,
                    sessionId,
                    organization.Id,
                    store.Id,
                    warehouse.Id);

                var firstPersistence =
                    new AuditPersistenceService(
                        options,
                        first);

                var secondPersistence =
                    new AuditPersistenceService(
                        options,
                        second);

                var firstSaved =
                    await firstPersistence
                        .SaveAuditWithDetailsAsync(
                            organization.Id,
                            store.Id,
                            warehouse.Id,
                            DateTime.UtcNow,
                            firstResults,
                            firstRisk,
                            idempotencyKey: key,
                            requestHash: firstHash,
                            cancellationToken: ct);

                Assert.False(
                    await observer.AuditRuns.AnyAsync(
                        x => x.OrganizationId ==
                            organization.Id,
                        ct));

                Assert.Null(
                    await secondPersistence
                        .TryGetExistingAuditAsync(
                            organization.Id,
                            store.Id,
                            warehouse.Id,
                            key,
                            secondHash,
                            ct));

                var pending =
                    secondPersistence.SaveAuditWithDetailsAsync(
                        organization.Id,
                        store.Id,
                        warehouse.Id,
                        DateTime.UtcNow,
                        secondResults,
                        secondRisk,
                        idempotencyKey: key,
                        requestHash: secondHash,
                        cancellationToken: ct);

                try
                {
                    await WaitForBlockingAsync(
                        observerConnection,
                        firstConnection.ProcessID,
                        secondConnection.ProcessID,
                        pending,
                        ct);

                    Assert.False(pending.IsCompleted);

                    if (scenario == "rollback")
                    {
                        await firstTransaction
                            .RollbackAsync(ct);
                    }
                    else
                    {
                        await firstTransaction
                            .CommitAsync(ct);
                    }

                    if (scenario == "conflicting")
                    {
                        await Assert.ThrowsAsync<
                            IdempotencyConflictException>(
                            async () =>
                            {
                                await pending;
                            });

                        expectedAuditId =
                            firstSaved.AuditId;
                    }
                    else
                    {
                        var secondSaved = await pending;

                        expectedAuditId =
                            secondSaved.AuditId;

                        if (scenario == "rollback")
                        {
                            Assert.NotEqual(
                                firstSaved.AuditId,
                                secondSaved.AuditId);
                        }
                        else
                        {
                            Assert.Equal(
                                firstSaved.AuditId,
                                secondSaved.AuditId);
                        }
                    }

                    Assert.Same(
                        secondTransaction,
                        second.Database.CurrentTransaction);

                    Assert.False(
                        second.ChangeTracker.HasChanges());

                    Assert.True(
                        second.HasAuditAuthorization(
                            organization.Id,
                            store.Id,
                            warehouse.Id));

                    var snapshot =
                        await secondPersistence
                            .GetPersistedAuditAsync(
                                organization.Id,
                                expectedAuditId,
                                ct);

                    Assert.NotNull(snapshot);

                    Assert.Equal(
                        2,
                        snapshot.Results.Count);

                    Assert.Equal(
                        10,
                        snapshot.TotalUnitsDiscrepancy);

                    await secondTransaction.CommitAsync(ct);

                    Assert.False(
                        second.HasAuditAuthorization(
                            organization.Id,
                            store.Id,
                            warehouse.Id));
                }
                finally
                {
                    if (!pending.IsCompleted)
                    {
                        timeout.Cancel();

                        try
                        {
                            await pending;
                        }
                        catch
                        {
                            // Preserve the original test failure.
                        }
                    }
                }
            }

            await using var verification =
                TestDatabase.CreateContext();

            var audits =
                await verification.AuditRuns
                    .AsNoTracking()
                    .Where(x =>
                        x.OrganizationId == organization.Id)
                    .ToListAsync();

            var audit = Assert.Single(audits);

            Assert.Equal(expectedAuditId, audit.Id);
            Assert.Equal(key, audit.IdempotencyKey);
            Assert.Equal(firstHash, audit.RequestHash);
            Assert.Equal(2, audit.TotalProducts);
            Assert.Equal(10, audit.TotalUnitsDiscrepancy);

            var persistedResults =
                await verification.AuditResults
                    .AsNoTracking()
                    .Where(x => x.AuditRunId == audit.Id)
                    .ToListAsync();

            Assert.Equal(2, persistedResults.Count);

            Assert.Equal(
                2,
                persistedResults
                    .Select(x => x.SKU)
                    .Distinct()
                    .Count());

            Assert.Contains(
                persistedResults,
                x => x.SKU == "CONCURRENT-001" &&
                     x.ShopifyQuantity == 100 &&
                     x.WarehouseQuantity == 90);

            Assert.Contains(
                persistedResults,
                x => x.SKU == "CONCURRENT-002" &&
                     x.ShopifyQuantity == 50 &&
                     x.WarehouseQuantity == 50);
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
                .Where(x =>
                    x.OrganizationId == organization.Id)
                .ExecuteDeleteAsync();

            await cleanup.Stores
                .Where(x => x.Id == store.Id)
                .ExecuteDeleteAsync();

            await cleanup.Warehouses
                .Where(x => x.Id == warehouse.Id)
                .ExecuteDeleteAsync();

            await cleanup.Organizations
                .Where(x => x.Id == organization.Id)
                .ExecuteDeleteAsync();

            await transaction.CommitAsync();
        }
    }

    private static async Task WaitForBlockingAsync(
        NpgsqlConnection observer,
        int blockingPid,
        int waitingPid,
        Task pendingOperation,
        CancellationToken cancellationToken)
    {
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (pendingOperation.IsCompleted)
            {
                await pendingOperation;

                throw new InvalidOperationException(
                    "Operation completed before blocking was observed.");
            }

            await using var command =
                observer.CreateCommand();

            command.CommandText =
                """
                SELECT @blocker =
                    ANY(pg_blocking_pids(@waiter))
                """;

            command.Parameters.AddWithValue(
                "blocker",
                blockingPid);

            command.Parameters.AddWithValue(
                "waiter",
                waitingPid);

            var result =
                await command.ExecuteScalarAsync(
                    cancellationToken);

            if (result is true)
            {
                return;
            }

            await Task.Delay(
                25,
                cancellationToken);
        }
    }
}
