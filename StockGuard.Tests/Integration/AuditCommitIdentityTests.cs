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

public sealed class AuditCommitIdentityTests
    : IClassFixture<StockGuardApiFactory>
{
    private readonly StockGuardApiFactory _factory;

    public AuditCommitIdentityTests(
        StockGuardApiFactory factory)
    {
        _factory = factory;
    }

    private static DefaultHttpContext CreateHttp(
        string cookie)
    {
        var http = new DefaultHttpContext();

        http.Request.Scheme = "https";
        http.Request.Host = new HostString("localhost");
        http.Request.Headers["Cookie"] = cookie;

        return http;
    }

    [Theory]
    [InlineData("original")]
    [InlineData("different-user-cookie")]
    [InlineData("different-session-cookie")]
    [InlineData("different-user-context")]
    [InlineData("different-session-context")]
    public async Task SecureCommit_RejectsIdentitySubstitution(
        string scenario)
    {
        _factory.VerifyDatabaseIsolation();

        await using var seed =
            TestDatabase.CreateContext();

        Assert.Equal(
            "stockguard_test",
            seed.Database.GetDbConnection().Database);

        var organization = new Organization
        {
            Name = $"Identity-{Guid.NewGuid():N}"
        };

        var store = new Store
        {
            OrganizationId = organization.Id,
            Name = "Identity Store",
            ShopifyDomain =
                $"{Guid.NewGuid():N}.myshopify.com"
        };

        var warehouse = new Warehouse
        {
            OrganizationId = organization.Id,
            Name = "Identity Warehouse"
        };

        try
        {
            seed.Organizations.Add(organization);
            seed.Stores.Add(store);
            seed.Warehouses.Add(warehouse);

            await seed.SaveChangesAsync();

            await using var original =
                await AuthenticatedTestSession.CreateAsync(
                    _factory,
                    organization.Id,
                    OrganizationRole.Owner);

            await using var other =
                await AuthenticatedTestSession.CreateAsync(
                    _factory,
                    organization.Id,
                    OrganizationRole.Owner);

            var originalSession = await seed.UserSessions
                .AsNoTracking()
                .SingleAsync(x =>
                    x.Id == original.SessionId);

            var generator = new SessionTokenGenerator();

            var secondaryToken =
                generator.GenerateToken();

            Assert.True(generator.TryHashToken(
                secondaryToken,
                out var secondaryHash));

            var secondary = new UserSession
            {
                UserId = original.UserId,
                TokenHash = secondaryHash,
                SecurityStamp =
                    originalSession.SecurityStamp,
                CreatedAtUtc =
                    originalSession.CreatedAtUtc,
                LastSeenAtUtc =
                    originalSession.LastSeenAtUtc,
                IdleExpiresAtUtc =
                    originalSession.IdleExpiresAtUtc,
                AbsoluteExpiresAtUtc =
                    originalSession.AbsoluteExpiresAtUtc,
                RememberMe = false
            };

            try
            {
                seed.UserSessions.Add(secondary);
                await seed.SaveChangesAsync();

                var originalCookie = string.Join(
                    "; ",
                    original.Client.DefaultRequestHeaders
                        .GetValues("Cookie"));

                var otherCookie = string.Join(
                    "; ",
                    other.Client.DefaultRequestHeaders
                        .GetValues("Cookie"));

                var secondaryCookie =
                    $"{SessionCookieService.CookieName}={secondaryToken}";

                var verified =
                    new VerifiedOrganizationContext(
                        original.UserId,
                        organization.Id,
                        OrganizationRole.Owner,
                        original.SessionId);

                var otherVerified =
                    new VerifiedOrganizationContext(
                        other.UserId,
                        organization.Id,
                        OrganizationRole.Owner,
                        other.SessionId);

                var secondaryVerified =
                    new VerifiedOrganizationContext(
                        original.UserId,
                        organization.Id,
                        OrganizationRole.Owner,
                        secondary.Id);

                var shopify = new List<InventoryRecord>
                {
                    new()
                    {
                        SKU = "IDENTITY-001",
                        Quantity = 100
                    }
                };

                var inventory = new List<InventoryRecord>
                {
                    new()
                    {
                        SKU = "IDENTITY-001",
                        Quantity = 90
                    }
                };

                var results = new InventoryAuditService()
                    .CompareInventory(shopify, inventory);

                var risk = new InventoryRiskService()
                    .CalculateRisk(results);

                var key = Guid.NewGuid().ToString("N");

                var hash =
                    AuditRequestHashService.ComputeHash(
                        organization.Id,
                        store.Id,
                        warehouse.Id,
                        shopify,
                        inventory);

                Guid auditId;

                await using (var scope =
                    _factory.Services.CreateAsyncScope())
                {
                    var services = scope.ServiceProvider;

                    var db = services.GetRequiredService<
                        StockGuardDbContext>();

                    Assert.Equal(
                        "stockguard_test",
                        db.Database.GetDbConnection().Database);

                    var authorization =
                        services.GetRequiredService<
                            AuditAuthorizationLockService>();

                    var validation =
                        services.GetRequiredService<
                            SessionValidationService>();

                    var cookies =
                        services.GetRequiredService<
                            SessionCookieService>();

                    var persistence =
                        services.GetRequiredService<
                            AuditPersistenceService>();

                    var originalHttp =
                        CreateHttp(originalCookie);

                    var otherHttp =
                        CreateHttp(otherCookie);

                    var secondaryHttp =
                        CreateHttp(secondaryCookie);

                    async Task AssertValidAsync(
                        HttpContext http,
                        Guid userId,
                        Guid sessionId)
                    {
                        var valid =
                            await validation.ValidateAsync(
                                cookies.Read(http.Request));

                        Assert.True(valid.Succeeded);
                        Assert.Equal(userId, valid.UserId);
                        Assert.Equal(
                            sessionId,
                            valid.SessionId);
                    }

                    await AssertValidAsync(
                        originalHttp,
                        original.UserId,
                        original.SessionId);

                    await AssertValidAsync(
                        otherHttp,
                        other.UserId,
                        other.SessionId);

                    await AssertValidAsync(
                        secondaryHttp,
                        original.UserId,
                        secondary.Id);

                    await using var transaction =
                        await authorization.AcquireAsync(
                            originalHttp,
                            verified,
                            store.Id,
                            warehouse.Id);

                    Assert.NotNull(transaction);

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

                    var commitHttp = scenario switch
                    {
                        "different-user-cookie" => otherHttp,
                        "different-user-context" => otherHttp,
                        "different-session-cookie" => secondaryHttp,
                        "different-session-context" => secondaryHttp,
                        _ => originalHttp
                    };

                    var commitContext = scenario switch
                    {
                        "different-user-context" =>
                            otherVerified,

                        "different-session-context" =>
                            secondaryVerified,

                        _ => verified
                    };

                    bool committed =
                        await authorization.TryCommitAsync(
                            transaction,
                            commitHttp,
                            commitContext,
                            store.Id,
                            warehouse.Id);

                    Assert.Equal(
                        scenario == "original",
                        committed);

                    if (committed)
                    {
                        Assert.False(
                            db.HasAuditAuthorization(
                                organization.Id,
                                store.Id,
                                warehouse.Id));
                    }
                    else
                    {
                        Assert.Same(
                            transaction,
                            db.Database.CurrentTransaction);

                        Assert.True(
                            db.HasExactAuditAuthorization(
                                transaction,
                                original.UserId,
                                original.SessionId,
                                organization.Id,
                                store.Id,
                                warehouse.Id));
                    }
                }

                await using var observer =
                    TestDatabase.CreateContext();

                int expected =
                    scenario == "original" ? 1 : 0;

                Assert.Equal(
                    expected,
                    await observer.AuditRuns.CountAsync(
                        x => x.OrganizationId ==
                            organization.Id));

                Assert.Equal(
                    expected,
                    await observer.AuditResults.CountAsync(
                        x => x.AuditRunId == auditId));

                if (expected == 1)
                {
                    var persisted =
                        await observer.AuditRuns
                            .AsNoTracking()
                            .SingleAsync(x =>
                                x.Id == auditId);

                    Assert.Equal(key, persisted.IdempotencyKey);
                    Assert.Equal(hash, persisted.RequestHash);
                    Assert.Equal(
                        10,
                        persisted.TotalUnitsDiscrepancy);
                }
            }
            finally
            {
                await using var sessionCleanup =
                    TestDatabase.CreateContext();

                Assert.Equal(
                    "stockguard_test",
                    sessionCleanup.Database
                        .GetDbConnection().Database);

                await sessionCleanup.UserSessions
                    .Where(x =>
                        x.Id == secondary.Id &&
                        x.UserId == original.UserId)
                    .ExecuteDeleteAsync();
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
