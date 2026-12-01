using System.Data;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using StockGuard.Api.Services.Authorization;
using StockGuard.Infrastructure.Data;
using StockGuard.Infrastructure.Data.Entities;
using StockGuard.Tests.Http;
using Xunit;

namespace StockGuard.Tests.Integration;

public sealed class ConcurrentAuditResourceRevocationTests
    : IClassFixture<StockGuardApiFactory>
{
    private readonly StockGuardApiFactory _factory;

    public ConcurrentAuditResourceRevocationTests(
        StockGuardApiFactory factory)
    {
        _factory = factory;
    }

    [Theory]
    [InlineData("membership", "audit-first")]
    [InlineData("membership", "revocation-first")]
    [InlineData("role", "audit-first")]
    [InlineData("role", "revocation-first")]
    [InlineData("organization", "audit-first")]
    [InlineData("organization", "revocation-first")]
    [InlineData("store", "audit-first")]
    [InlineData("store", "revocation-first")]
    [InlineData("warehouse", "audit-first")]
    [InlineData("warehouse", "revocation-first")]
    public async Task ConcurrentResourceChange_RespectsAuthorizationBoundary(
        string resource,
        string scenario)
    {
        _factory.VerifyDatabaseIsolation();

        await using var seed = TestDatabase.CreateContext();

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

            await using var auditScope =
                _factory.Services.CreateAsyncScope();

            await using var revokeScope =
                _factory.Services.CreateAsyncScope();

            var auditDb = auditScope.ServiceProvider
                .GetRequiredService<StockGuardDbContext>();

            var revokeDb = revokeScope.ServiceProvider
                .GetRequiredService<StockGuardDbContext>();

            var authorization = auditScope.ServiceProvider
                .GetRequiredService<
                    AuditAuthorizationLockService>();


            Assert.Equal(
                "stockguard_test",
                auditDb.Database.GetDbConnection().Database);

            Assert.Equal(
                "stockguard_test",
                revokeDb.Database.GetDbConnection().Database);

            using var timeout =
                new CancellationTokenSource(
                    TimeSpan.FromSeconds(30));

            var ct = timeout.Token;

            await auditDb.Database.OpenConnectionAsync(ct);
            await revokeDb.Database.OpenConnectionAsync(ct);

            var auditConnection =
                (NpgsqlConnection)auditDb.Database.GetDbConnection();

            var revokeConnection =
                (NpgsqlConnection)revokeDb.Database.GetDbConnection();

            int auditPid = auditConnection.ProcessID;
            int revokePid = revokeConnection.ProcessID;

            Assert.NotEqual(auditPid, revokePid);

            await using var observer =
                TestDatabase.CreateContext();

            Assert.Equal(
                "stockguard_test",
                observer.Database.GetDbConnection().Database);

            await observer.Database.OpenConnectionAsync(ct);

            var observerConnection =
                (NpgsqlConnection)observer.Database.GetDbConnection();

            if (scenario == "revocation-first")
            {
                await using var revokeTransaction =
                    await revokeDb.Database.BeginTransactionAsync(
                        IsolationLevel.ReadCommitted,
                        ct);

                var affected = await ApplyChangeAsync(
                    revokeDb,
                    resource,
                    session.UserId,
                    organization.Id,
                    store.Id,
                    warehouse.Id,
                    ct);

                Assert.Equal(1, affected);

                var pendingAudit =
                    authorization.AcquireAsync(
                        http,
                        verified,
                        store.Id,
                        warehouse.Id,
                        ct);

                try
                {
                    await WaitForBlockingAsync(
                        observerConnection,
                        auditPid,
                        revokePid,
                        pendingAudit,
                        ct);

                    Assert.False(pendingAudit.IsCompleted);

                    await revokeTransaction.CommitAsync(ct);

                    await using var denied =
                        await pendingAudit;

                    Assert.Null(denied);

                    Assert.Null(
                        auditDb.Database.CurrentTransaction);
                }
                finally
                {
                    if (!pendingAudit.IsCompleted)
                    {
                        timeout.Cancel();
                        try
                        {
                            await using var abandoned =
                                await pendingAudit;
                        }
                        catch (OperationCanceledException)
                        {
                        }
                    }
                }
            }
            else
            {
                await using var auditTransaction =
                    await authorization.AcquireAsync(
                        http,
                        verified,
                        store.Id,
                        warehouse.Id,
                        ct);

                Assert.NotNull(auditTransaction);

                Assert.True(
                    auditDb.HasAuditAuthorization(
                        organization.Id,
                        store.Id,
                        warehouse.Id));

                var pendingRevocation = ApplyChangeAsync(
                    revokeDb,
                    resource,
                    session.UserId,
                    organization.Id,
                    store.Id,
                    warehouse.Id,
                    ct);

                try
                {
                    await WaitForBlockingAsync(
                        observerConnection,
                        revokePid,
                        auditPid,
                        pendingRevocation,
                        ct);

                    Assert.False(
                        pendingRevocation.IsCompleted);

                    Assert.True(await IsAuthorizedAsync(
                        observer,
                        session.UserId,
                        organization.Id,
                        store.Id,
                        warehouse.Id,
                        ct));

                    await auditTransaction.CommitAsync(ct);

                    Assert.Equal(1, await pendingRevocation);
                }
                finally
                {
                    if (!pendingRevocation.IsCompleted)
                    {
                        timeout.Cancel();

                        try
                        {
                            await pendingRevocation;
                        }
                        catch (OperationCanceledException)
                        {
                        }
                    }
                }
            }

            Assert.False(await IsAuthorizedAsync(
                observer,
                session.UserId,
                organization.Id,
                store.Id,
                warehouse.Id,
                ct));

            var unchangedSession =
                await observer.UserSessions
                    .AsNoTracking()
                    .SingleAsync(
                        x => x.Id == session.SessionId,
                        ct);

            Assert.Null(unchangedSession.RevokedAtUtc);

            Assert.False(
                auditDb.HasAuditAuthorization(
                    organization.Id,
                    store.Id,
                    warehouse.Id));

            await using var subsequent =
                await authorization.AcquireAsync(
                    http,
                    verified,
                    store.Id,
                    warehouse.Id,
                    ct);

            Assert.Null(subsequent);

            Assert.Null(
                auditDb.Database.CurrentTransaction);

            Assert.False(
                await observer.AuditRuns.AnyAsync(
                    x => x.OrganizationId == organization.Id,
                    ct));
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

    private static Task<int> ApplyChangeAsync(
        StockGuardDbContext db,
        string resource,
        Guid userId,
        Guid organizationId,
        Guid storeId,
        Guid warehouseId,
        CancellationToken ct)
    {
        return resource switch
        {
            "membership" => db.OrganizationMemberships
                .Where(x =>
                    x.UserId == userId &&
                    x.OrganizationId == organizationId)
                .ExecuteUpdateAsync(
                    setters => setters.SetProperty(
                        x => x.IsActive, false), ct),

            "role" => db.OrganizationMemberships
                .Where(x =>
                    x.UserId == userId &&
                    x.OrganizationId == organizationId)
                .ExecuteUpdateAsync(
                    setters => setters.SetProperty(
                        x => x.Role,
                        OrganizationRole.Viewer), ct),

            "organization" => db.Organizations
                .Where(x => x.Id == organizationId)
                .ExecuteUpdateAsync(
                    setters => setters.SetProperty(
                        x => x.IsActive, false), ct),

            "store" => db.Stores
                .Where(x =>
                    x.Id == storeId &&
                    x.OrganizationId == organizationId)
                .ExecuteUpdateAsync(
                    setters => setters.SetProperty(
                        x => x.IsActive, false), ct),

            "warehouse" => db.Warehouses
                .Where(x =>
                    x.Id == warehouseId &&
                    x.OrganizationId == organizationId)
                .ExecuteUpdateAsync(
                    setters => setters.SetProperty(
                        x => x.IsActive, false), ct),

            _ => throw new ArgumentOutOfRangeException(
                nameof(resource))
        };
    }

    private static async Task<bool> IsAuthorizedAsync(
        StockGuardDbContext db,
        Guid userId,
        Guid organizationId,
        Guid storeId,
        Guid warehouseId,
        CancellationToken ct)
    {
        bool membership = await db.OrganizationMemberships
            .AsNoTracking()
            .AnyAsync(x =>
                x.UserId == userId &&
                x.OrganizationId == organizationId &&
                x.IsActive &&
                x.Role == OrganizationRole.Owner, ct);

        bool organization = await db.Organizations
            .AsNoTracking()
            .AnyAsync(x =>
                x.Id == organizationId &&
                x.IsActive, ct);

        bool store = await db.Stores
            .AsNoTracking()
            .AnyAsync(x =>
                x.Id == storeId &&
                x.OrganizationId == organizationId &&
                x.IsActive, ct);

        bool warehouse = await db.Warehouses
            .AsNoTracking()
            .AnyAsync(x =>
                x.Id == warehouseId &&
                x.OrganizationId == organizationId &&
                x.IsActive, ct);

        return membership &&
               organization &&
               store &&
               warehouse;
    }

    private static async Task WaitForBlockingAsync(
        NpgsqlConnection observer,
        int waitingPid,
        int blockingPid,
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

            await using var command = observer.CreateCommand();

            command.CommandText =
                """
                SELECT @blocker =
                    ANY(pg_blocking_pids(@waiter))
                """;

            command.Parameters.AddWithValue(
                "blocker", blockingPid);

            command.Parameters.AddWithValue(
                "waiter", waitingPid);

            var result = await command.ExecuteScalarAsync(
                cancellationToken);

            if (result is true)
            {
                return;
            }

            await Task.Delay(25, cancellationToken);
        }
    }
}
