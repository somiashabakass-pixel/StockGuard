using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using StockGuard.Api.Services.Auth;
using StockGuard.Api.Services.Authorization;
using StockGuard.Core.Models;
using StockGuard.Core.Services;
using StockGuard.Infrastructure.Data;
using StockGuard.Infrastructure.Data.Entities;
using StockGuard.Tests.Http;
using Xunit;

namespace StockGuard.Tests.Integration;

public sealed class AuditCommitExpirationTests
    : IClassFixture<StockGuardApiFactory>
{
    private readonly StockGuardApiFactory _factory;

    public AuditCommitExpirationTests(
        StockGuardApiFactory factory)
    {
        _factory = factory;
    }

    private sealed class ControlledClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; }

        public override DateTimeOffset GetUtcNow() => Now;
    }

    [Theory]
    [InlineData("valid")]
    [InlineData("idle")]
    [InlineData("absolute")]
    [InlineData("cancelled")]
    [InlineData("idle-replay")]
    [InlineData("absolute-replay")]
    public async Task SecureCommit_EnforcesSessionLifetime(
        string scenario)
    {
        _factory.VerifyDatabaseIsolation();

        await using var seed = TestDatabase.CreateContext();

        Assert.Equal(
            "stockguard_test",
            seed.Database.GetDbConnection().Database);

        var organization = new Organization
        {
            Name = $"Expiration-{Guid.NewGuid():N}"
        };

        var store = new Store
        {
            OrganizationId = organization.Id,
            Name = "Expiration Store",
            ShopifyDomain =
                $"{Guid.NewGuid():N}.myshopify.com"
        };

        var warehouse = new Warehouse
        {
            OrganizationId = organization.Id,
            Name = "Expiration Warehouse"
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

            var lifetime = await seed.UserSessions
                .AsNoTracking()
                .SingleAsync(x => x.Id == session.SessionId);

            var clock = new ControlledClock
            {
                Now = DateTimeOffset.UtcNow
            };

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
                new() { SKU = "EXPIRY-001", Quantity = 100 }
            };

            var inventory = new List<InventoryRecord>
            {
                new() { SKU = "EXPIRY-001", Quantity = 90 }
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

            bool replay = scenario.EndsWith(
                "-replay",
                StringComparison.Ordinal);

            bool absolute = scenario.StartsWith(
                "absolute",
                StringComparison.Ordinal);

            if (absolute)
            {
                await seed.UserSessions
                    .Where(x => x.Id == session.SessionId)
                    .ExecuteUpdateAsync(setters => setters
                        .SetProperty(
                            x => x.IdleExpiresAtUtc,
                            lifetime.AbsoluteExpiresAtUtc));

                lifetime.IdleExpiresAtUtc =
                    lifetime.AbsoluteExpiresAtUtc;
            }

            Guid auditId = Guid.Empty;

            if (replay)
            {
                var standalone = new AuditPersistenceService(
                    TestDatabase.CreateOptions());

                var existing =
                    await standalone.SaveAuditWithDetailsAsync(
                        organization.Id,
                        store.Id,
                        warehouse.Id,
                        DateTime.UtcNow,
                        results,
                        risk,
                        idempotencyKey: key,
                        requestHash: hash);

                auditId = existing.AuditId;
            }

            await using (var scope =
                _factory.Services.CreateAsyncScope())
            {
                var services = scope.ServiceProvider;

                var db = services
                    .GetRequiredService<StockGuardDbContext>();

                Assert.Equal(
                    "stockguard_test",
                    db.Database.GetDbConnection().Database);

                var validation = new SessionValidationService(
                    db,
                    services.GetRequiredService<
                        SessionTokenGenerator>(),
                    clock);

                var authorization =
                    new AuditAuthorizationLockService(
                        db,
                        validation,
                        services.GetRequiredService<
                            SessionCookieService>(),
                        services.GetRequiredService<
                            OrganizationPermissionService>());

                var persistence = services
                    .GetRequiredService<AuditPersistenceService>();

                await using var transaction =
                    await authorization.AcquireAsync(
                        http,
                        verified,
                        store.Id,
                        warehouse.Id);

                Assert.NotNull(transaction);

                if (replay)
                {
                    var existing =
                        await persistence.TryGetExistingAuditAsync(
                            organization.Id,
                            store.Id,
                            warehouse.Id,
                            key,
                            hash);

                    Assert.NotNull(existing);
                    Assert.Equal(auditId, existing.AuditId);
                }
                else
                {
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

                    auditId = saved.AuditId;
                }

                var snapshot =
                    await persistence.GetPersistedAuditAsync(
                        organization.Id,
                        auditId);

                Assert.NotNull(snapshot);
                Assert.Single(snapshot.Results);
                Assert.Equal(10, snapshot.TotalUnitsDiscrepancy);

                if (scenario.StartsWith(
                    "idle",
                    StringComparison.Ordinal))
                {
                    clock.Now = new DateTimeOffset(
                        lifetime.IdleExpiresAtUtc);
                }
                else if (absolute)
                {
                    clock.Now = new DateTimeOffset(
                        lifetime.AbsoluteExpiresAtUtc);
                }

                if (scenario == "cancelled")
                {
                    using var cancellation =
                        new CancellationTokenSource();

                    cancellation.Cancel();

                    await Assert.ThrowsAnyAsync<
                        OperationCanceledException>(
                        () => authorization.TryCommitAsync(
                            transaction,
                            http,
                            verified,
                            store.Id,
                            warehouse.Id,
                            cancellation.Token));
                }
                else
                {
                    bool committed =
                        await authorization.TryCommitAsync(
                            transaction,
                            http,
                            verified,
                            store.Id,
                            warehouse.Id);

                    Assert.Equal(
                        scenario == "valid",
                        committed);
                }

                if (scenario != "valid")
                {
                    Assert.Same(
                        transaction,
                        db.Database.CurrentTransaction);
                }
                else
                {
                    Assert.False(
                        db.HasAuditAuthorization(
                            organization.Id,
                            store.Id,
                            warehouse.Id));
                }
            }

            await using var observer =
                TestDatabase.CreateContext();

            bool shouldExist =
                replay || scenario == "valid";

            Assert.Equal(
                shouldExist ? 1 : 0,
                await observer.AuditRuns.CountAsync(
                    x => x.OrganizationId == organization.Id));

            Assert.Equal(
                shouldExist ? 1 : 0,
                await observer.AuditResults.CountAsync(
                    x => x.AuditRunId == auditId));

            if (shouldExist)
            {
                var persisted = await observer.AuditRuns
                    .AsNoTracking()
                    .SingleAsync(x => x.Id == auditId);

                Assert.Equal(key, persisted.IdempotencyKey);
                Assert.Equal(hash, persisted.RequestHash);
                Assert.Equal(
                    10,
                    persisted.TotalUnitsDiscrepancy);
            }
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
