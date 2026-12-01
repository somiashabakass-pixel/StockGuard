using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using StockGuard.Api.Services.Authorization;
using StockGuard.Core.Models;
using StockGuard.Core.Services;
using StockGuard.Infrastructure.Data;
using StockGuard.Infrastructure.Data.Entities;
using StockGuard.Tests.Http;
using Xunit;

namespace StockGuard.Tests.Integration;

public sealed class AuthorizedAuditAtomicityTests
    : IClassFixture<StockGuardApiFactory>
{
    private readonly StockGuardApiFactory _factory;

    public AuthorizedAuditAtomicityTests(
        StockGuardApiFactory factory)
    {
        _factory = factory;
    }

    [Theory]
    [InlineData("commit")]
    [InlineData("rollback")]
    [InlineData("dispose")]
    public async Task AuthorizedAudit_RespectsTransactionBoundary(
        string operation)
    {
        _factory.VerifyDatabaseIsolation();

        await using var seed = TestDatabase.CreateContext();

        Assert.Equal(
            "stockguard_test",
            seed.Database.GetDbConnection().Database);

        var organization = new Organization
        {
            Name = $"Atomicity-{Guid.NewGuid():N}"
        };

        var store = new Store
        {
            OrganizationId = organization.Id,
            Name = "Atomicity Store",
            ShopifyDomain =
                $"{Guid.NewGuid():N}.myshopify.com"
        };

        var warehouse = new Warehouse
        {
            OrganizationId = organization.Id,
            Name = "Atomicity Warehouse"
        };

        try
        {
            seed.Organizations.Add(organization);
            seed.Stores.Add(store);
            seed.Warehouses.Add(warehouse);

            await seed.SaveChangesAsync();

            await using var session =
                await AuthenticatedTestSession.CreateAsync(
                    _factory,
                    organization.Id,
                    OrganizationRole.Owner);

            var http = new DefaultHttpContext();

            http.Request.Scheme = "https";
            http.Request.Host = new HostString("localhost");

            http.Request.Headers["Cookie"] =
                string.Join(
                    "; ",
                    session.Client.DefaultRequestHeaders
                        .GetValues("Cookie"));

            var verified = new VerifiedOrganizationContext(
                session.UserId,
                organization.Id,
                OrganizationRole.Owner,
                session.SessionId);

            var shopify = new List<InventoryRecord>
            {
                new()
                {
                    SKU = "ATOMICITY-001",
                    Quantity = 100
                },
                new()
                {
                    SKU = "ATOMICITY-002",
                    Quantity = 50
                }
            };

            var inventory = new List<InventoryRecord>
            {
                new()
                {
                    SKU = "ATOMICITY-001",
                    Quantity = 90
                },
                new()
                {
                    SKU = "ATOMICITY-002",
                    Quantity = 50
                }
            };

            var results = new InventoryAuditService()
                .CompareInventory(shopify, inventory);

            var risk = new InventoryRiskService()
                .CalculateRisk(results);

            var key = Guid.NewGuid().ToString("N");

            var hash = AuditRequestHashService.ComputeHash(
                organization.Id,
                store.Id,
                warehouse.Id,
                shopify,
                inventory);

            Guid firstAuditId;

            await using (var scope =
                _factory.Services.CreateAsyncScope())
            {
                var db = scope.ServiceProvider
                    .GetRequiredService<StockGuardDbContext>();

                var authorization = scope.ServiceProvider
                    .GetRequiredService<
                        AuditAuthorizationLockService>();

                var persistence = scope.ServiceProvider
                    .GetRequiredService<
                        AuditPersistenceService>();

                Assert.Equal(
                    "stockguard_test",
                    db.Database.GetDbConnection().Database);

                await using var transaction =
                    await authorization.AcquireAsync(
                        http,
                        verified,
                        store.Id,
                        warehouse.Id);

                Assert.NotNull(transaction);

                Assert.True(
                    db.HasAuditAuthorization(
                        organization.Id,
                        store.Id,
                        warehouse.Id));

                var beforeSave =
                    await persistence.TryGetExistingAuditAsync(
                        organization.Id,
                        store.Id,
                        warehouse.Id,
                        key,
                        hash);

                Assert.Null(beforeSave);

                var saved =
                    await persistence.SaveAuditWithDetailsAsync(
                        organization.Id,
                        store.Id,
                        warehouse.Id,
                        DateTime.UtcNow,
                        results,
                        risk,
                        idempotencyKey: key,
                        requestHash: hash);

                firstAuditId = saved.AuditId;

                var snapshot =
                    await persistence.GetPersistedAuditAsync(
                        organization.Id,
                        firstAuditId);

                Assert.NotNull(snapshot);
                Assert.Equal(firstAuditId, snapshot.AuditId);
                Assert.Equal(2, snapshot.Results.Count);
                Assert.Equal(10, snapshot.TotalUnitsDiscrepancy);

                await using var observer =
                    TestDatabase.CreateContext();

                Assert.Equal(
                    "stockguard_test",
                    observer.Database.GetDbConnection().Database);

                Assert.False(
                    await observer.AuditRuns.AnyAsync(
                        x => x.Id == firstAuditId));

                Assert.False(
                    await observer.AuditResults.AnyAsync(
                        x => x.AuditRunId == firstAuditId));

                if (operation == "commit")
                {
                    await transaction.CommitAsync();
                }
                else if (operation == "rollback")
                {
                    await transaction.RollbackAsync();
                }
            }

            bool committed = operation == "commit";

            await using (var observer =
                TestDatabase.CreateContext())
            {
                Assert.Equal(
                    "stockguard_test",
                    observer.Database.GetDbConnection().Database);

                Assert.Equal(
                    committed ? 1 : 0,
                    await observer.AuditRuns.CountAsync(
                        x => x.Id == firstAuditId));

                Assert.Equal(
                    committed ? 2 : 0,
                    await observer.AuditResults.CountAsync(
                        x => x.AuditRunId == firstAuditId));
            }

            Guid finalAuditId;

            await using (var scope =
                _factory.Services.CreateAsyncScope())
            {
                var db = scope.ServiceProvider
                    .GetRequiredService<StockGuardDbContext>();

                var authorization = scope.ServiceProvider
                    .GetRequiredService<
                        AuditAuthorizationLockService>();

                var persistence = scope.ServiceProvider
                    .GetRequiredService<
                        AuditPersistenceService>();

                Assert.Equal(
                    "stockguard_test",
                    db.Database.GetDbConnection().Database);

                await using var transaction =
                    await authorization.AcquireAsync(
                        http,
                        verified,
                        store.Id,
                        warehouse.Id);

                Assert.NotNull(transaction);

                var replay =
                    await persistence.TryGetExistingAuditAsync(
                        organization.Id,
                        store.Id,
                        warehouse.Id,
                        key,
                        hash);

                if (committed)
                {
                    Assert.NotNull(replay);
                    Assert.Equal(firstAuditId, replay.AuditId);
                    Assert.Equal(2, replay.Results.Count);
                }
                else
                {
                    Assert.Null(replay);

                    Assert.Null(
                        await persistence.GetPersistedAuditAsync(
                            organization.Id,
                            firstAuditId));
                }

                var retry =
                    await persistence.SaveAuditWithDetailsAsync(
                        organization.Id,
                        store.Id,
                        warehouse.Id,
                        DateTime.UtcNow,
                        results,
                        risk,
                        idempotencyKey: key,
                        requestHash: hash);

                finalAuditId = retry.AuditId;

                if (committed)
                {
                    Assert.Equal(firstAuditId, finalAuditId);
                }
                else
                {
                    Assert.NotEqual(firstAuditId, finalAuditId);
                }

                await transaction.CommitAsync();

                Assert.False(
                    db.HasAuditAuthorization(
                        organization.Id,
                        store.Id,
                        warehouse.Id));
            }

            await using var verification =
                TestDatabase.CreateContext();

            Assert.Equal(
                "stockguard_test",
                verification.Database.GetDbConnection().Database);

            var finalAudit = await verification.AuditRuns
                .AsNoTracking()
                .SingleAsync(x =>
                    x.OrganizationId == organization.Id);

            Assert.Equal(finalAuditId, finalAudit.Id);
            Assert.Equal(key, finalAudit.IdempotencyKey);
            Assert.Equal(hash, finalAudit.RequestHash);
            Assert.Equal("Completed", finalAudit.Status);
            Assert.Equal(2, finalAudit.TotalProducts);
            Assert.Equal(10, finalAudit.TotalUnitsDiscrepancy);

            Assert.Equal(
                2,
                await verification.AuditResults.CountAsync(
                    x => x.AuditRunId == finalAuditId));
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
}
