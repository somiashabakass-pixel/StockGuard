using System.Data;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using StockGuard.Api.Services.Auth;
using StockGuard.Api.Services.Authorization;
using StockGuard.Infrastructure.Data;
using StockGuard.Infrastructure.Data.Entities;
using StockGuard.Tests.Http;
using Xunit;

namespace StockGuard.Tests.Integration;

public sealed class ConcurrentAuditRevocationTests
    : IClassFixture<StockGuardApiFactory>
{
    private readonly StockGuardApiFactory _factory;

    public ConcurrentAuditRevocationTests(
        StockGuardApiFactory factory)
    {
        _factory = factory;
    }

    [Theory]
    [InlineData("audit-commit")]
    [InlineData("audit-rollback")]
    [InlineData("revocation-first")]
    public async Task ConcurrentRevocation_RespectsAuthorizationBoundary(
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

            var token = new SessionCookieService()
                .Read(http.Request);

            Assert.False(string.IsNullOrWhiteSpace(token));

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

            var revocation = revokeScope.ServiceProvider
                .GetRequiredService<
                    SessionRevocationService>();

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

                var lockedUsers = await revokeDb.Users
                    .FromSqlInterpolated(
                        $"""
                        SELECT * FROM users
                        WHERE "Id" = {session.UserId}
                        FOR UPDATE
                        """)
                    .AsNoTracking()
                    .ToListAsync(ct);

                Assert.Single(lockedUsers);

                var affected = await revokeDb.UserSessions
                    .Where(x =>
                        x.Id == session.SessionId &&
                        x.UserId == session.UserId)
                    .ExecuteUpdateAsync(
                        setters => setters.SetProperty(
                            x => x.RevokedAtUtc,
                            x => (DateTime?)DateTime.UtcNow),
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

                var pendingRevocation =
                    revocation.RevokeAsync(token, ct);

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

                    var visibleSession =
                        await observer.UserSessions
                            .AsNoTracking()
                            .SingleAsync(
                                x => x.Id == session.SessionId,
                                ct);

                    Assert.Null(
                        visibleSession.RevokedAtUtc);

                    if (scenario == "audit-commit")
                    {
                        await auditTransaction.CommitAsync(ct);
                    }
                    else
                    {
                        await auditTransaction.RollbackAsync(ct);
                    }

                    await pendingRevocation;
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

            var revokedSession =
                await observer.UserSessions
                    .AsNoTracking()
                    .SingleAsync(
                        x => x.Id == session.SessionId,
                        ct);

            Assert.NotNull(
                revokedSession.RevokedAtUtc);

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
