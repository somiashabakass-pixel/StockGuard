using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using StockGuard.Api.Services.Authorization;
using StockGuard.Infrastructure.Data;
using StockGuard.Infrastructure.Data.Entities;
using StockGuard.Tests.Http;
using Xunit;

namespace StockGuard.Tests.Integration;

public sealed class AuditAuthorizationLockTests
    : IClassFixture<StockGuardApiFactory>
{
    private readonly StockGuardApiFactory _factory;

    public AuditAuthorizationLockTests(
        StockGuardApiFactory factory)
    {
        _factory = factory;
    }

    [Theory]
    [InlineData("owner", true)]
    [InlineData("admin", true)]
    [InlineData("analyst", true)]
    [InlineData("viewer", false)]
    [InlineData("wrong-session", false)]
    [InlineData("missing-session", false)]
    [InlineData("wrong-user", false)]
    [InlineData("revoked-session", false)]
    [InlineData("expired-session", false)]
    [InlineData("inactive-store", false)]
    [InlineData("inactive-warehouse", false)]
    [InlineData("inactive-membership", false)]
    [InlineData("inactive-organization", false)]
    public async Task AuthorizationLock_RequiresValidAccess(
        string scenario,
        bool expected)
    {
        _factory.VerifyDatabaseIsolation();

        await using var db = TestDatabase.CreateContext();

        Assert.Equal(
            "stockguard_test",
            db.Database.GetDbConnection().Database);

        var organization = new Organization
        {
            Name = $"Lock-Test-{Guid.NewGuid():N}"
        };

        var store = new Store
        {
            OrganizationId = organization.Id,
            Name = "Lock Test Store",
            ShopifyDomain =
                $"{Guid.NewGuid():N}.myshopify.com"
        };

        var warehouse = new Warehouse
        {
            OrganizationId = organization.Id,
            Name = "Lock Test Warehouse"
        };

        db.Organizations.Add(organization);
        db.Stores.Add(store);
        db.Warehouses.Add(warehouse);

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

            await using var session =
                await AuthenticatedTestSession.CreateAsync(
                    _factory,
                    organization.Id,
                    role);

            var http = new DefaultHttpContext();

            http.Request.Scheme = "https";
            http.Request.Host = new HostString("localhost");

            http.Request.Headers["Cookie"] =
                string.Join(
                    "; ",
                    session.Client.DefaultRequestHeaders
                        .GetValues("Cookie"));

            Guid? sessionId = scenario switch
            {
                "wrong-session" => Guid.NewGuid(),
                "missing-session" => null,
                _ => session.SessionId
            };

            var userId = scenario == "wrong-user"
                ? Guid.NewGuid()
                : session.UserId;

            var verified = new VerifiedOrganizationContext(
                userId,
                organization.Id,
                role,
                sessionId);

            if (scenario == "revoked-session")
            {
                await db.UserSessions
                    .Where(x => x.Id == session.SessionId)
                    .ExecuteUpdateAsync(setters => setters
                        .SetProperty(
                            x => x.RevokedAtUtc,
                            (DateTime?)DateTime.UtcNow));
            }

            if (scenario == "expired-session")
            {
                var expiredAt = DateTime.UtcNow.AddMinutes(-1);

                await db.UserSessions
                    .Where(x => x.Id == session.SessionId)
                    .ExecuteUpdateAsync(setters => setters
                        .SetProperty(
                            x => x.IdleExpiresAtUtc,
                            expiredAt));
            }

            if (scenario == "inactive-store")
            {
                await db.Stores
                    .Where(x => x.Id == store.Id)
                    .ExecuteUpdateAsync(setters => setters
                        .SetProperty(x => x.IsActive, false));
            }

            if (scenario == "inactive-warehouse")
            {
                await db.Warehouses
                    .Where(x => x.Id == warehouse.Id)
                    .ExecuteUpdateAsync(setters => setters
                        .SetProperty(x => x.IsActive, false));
            }

            if (scenario == "inactive-membership")
            {
                await db.OrganizationMemberships
                    .Where(x =>
                        x.UserId == session.UserId &&
                        x.OrganizationId == organization.Id)
                    .ExecuteUpdateAsync(setters => setters
                        .SetProperty(x => x.IsActive, false));
            }

            if (scenario == "inactive-organization")
            {
                await db.Organizations
                    .Where(x => x.Id == organization.Id)
                    .ExecuteUpdateAsync(setters => setters
                        .SetProperty(x => x.IsActive, false));
            }

            await using var scope =
                _factory.Services.CreateAsyncScope();

            var service = scope.ServiceProvider
                .GetRequiredService<
                    AuditAuthorizationLockService>();

            var scopedDb = scope.ServiceProvider
                .GetRequiredService<StockGuardDbContext>();

            Assert.Equal(
                "stockguard_test",
                scopedDb.Database.GetDbConnection().Database);

            await using var transaction =
                await service.AcquireAsync(
                    http,
                    verified,
                    store.Id,
                    warehouse.Id);

            Assert.Equal(expected, transaction is not null);

            Assert.Equal(
                expected,
                scopedDb.HasAuditAuthorization(
                    organization.Id));

            Assert.Equal(
                expected,
                scopedDb.HasAuditAuthorization(
                    organization.Id,
                    store.Id,
                    warehouse.Id));

            if (transaction is not null)
            {
                Assert.Same(
                    transaction,
                    scopedDb.Database.CurrentTransaction);

                Assert.False(
                    scopedDb.HasAuditAuthorization(
                        Guid.NewGuid(),
                        store.Id,
                        warehouse.Id));

                Assert.False(
                    scopedDb.HasAuditAuthorization(
                        organization.Id,
                        Guid.NewGuid(),
                        warehouse.Id));

                Assert.False(
                    scopedDb.HasAuditAuthorization(
                        organization.Id,
                        store.Id,
                        Guid.NewGuid()));

                await transaction.RollbackAsync();
            }

            Assert.Null(
                scopedDb.Database.CurrentTransaction);

            Assert.False(
                scopedDb.HasAuditAuthorization(
                    organization.Id));

            Assert.False(
                scopedDb.HasAuditAuthorization(
                    organization.Id,
                    store.Id,
                    warehouse.Id));

            await using var nextTransaction =
                await scopedDb.Database.BeginTransactionAsync(
                    System.Data.IsolationLevel.ReadCommitted);

            Assert.False(
                scopedDb.HasAuditAuthorization(
                    organization.Id));

            Assert.False(
                scopedDb.HasAuditAuthorization(
                    organization.Id,
                    store.Id,
                    warehouse.Id));

            await nextTransaction.RollbackAsync();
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

    [Fact]
    public void VerifiedContext_RejectsEmptySessionId()
    {
        Assert.Throws<ArgumentException>(() =>
            new VerifiedOrganizationContext(
                Guid.NewGuid(),
                Guid.NewGuid(),
                OrganizationRole.Owner,
                Guid.Empty));
    }
}
