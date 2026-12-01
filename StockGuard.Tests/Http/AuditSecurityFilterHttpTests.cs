using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using StockGuard.Api.Services.Auth;
using StockGuard.Infrastructure.Data.Entities;
using StockGuard.Tests.Integration;
using Xunit;

namespace StockGuard.Tests.Http;

public sealed class AuditSecurityFilterHttpTests
    : IClassFixture<StockGuardApiFactory>
{
    private readonly StockGuardApiFactory _factory;

    public AuditSecurityFilterHttpTests(
        StockGuardApiFactory factory)
    {
        _factory = factory;
    }

    [Theory]
    [InlineData("owner", 200)]
    [InlineData("admin", 200)]
    [InlineData("analyst", 200)]
    [InlineData("viewer", 403)]
    [InlineData("anonymous", 401)]
    [InlineData("foreign-organization", 403)]
    [InlineData("revoked-membership", 403)]
    [InlineData("missing-csrf", 403)]
    [InlineData("invalid-csrf", 403)]
    [InlineData("missing-csrf-cookie", 403)]
    [InlineData("duplicate-csrf", 403)]
    [InlineData("foreign-store", 403)]
    [InlineData("foreign-warehouse", 403)]
    [InlineData("foreign-both", 403)]
    [InlineData("inactive-store", 403)]
    [InlineData("inactive-warehouse", 403)]
    [InlineData("inactive-organization", 403)]
    [InlineData("cross-site", 403)]
    [InlineData("same-site", 403)]
    [InlineData("unknown-store", 403)]
    [InlineData("unknown-warehouse", 403)]
    [InlineData("empty-store", 403)]
    [InlineData("empty-warehouse", 403)]
    [InlineData("foreign-session-csrf", 403)]
    public async Task AuditSecurity_EnforcesBoundaries(
        string scenario,
        int expectedStatus)
    {
        _factory.VerifyDatabaseIsolation();

        using var probeFactory =
            _factory.WithWebHostBuilder(builder =>
            {
                builder.ConfigureTestServices(services =>
                {
                    services.AddControllers()
                        .AddApplicationPart(
                            typeof(AuditSecurityProbeController)
                                .Assembly);
                });
            });

        await using var db = TestDatabase.CreateContext();

        Assert.Equal(
            "stockguard_test",
            db.Database.GetDbConnection().Database);

        var first = new Organization
        {
            Name = $"Security-A-{Guid.NewGuid():N}"
        };

        var second = new Organization
        {
            Name = $"Security-B-{Guid.NewGuid():N}"
        };

        var firstStore = new Store
        {
            OrganizationId = first.Id,
            Name = "First Store",
            ShopifyDomain =
                $"{Guid.NewGuid():N}.myshopify.com",
            IsActive = scenario != "inactive-store"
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
            Name = "First Warehouse",
            IsActive = scenario != "inactive-warehouse"
        };

        var secondWarehouse = new Warehouse
        {
            OrganizationId = second.Id,
            Name = "Second Warehouse"
        };

        db.Organizations.AddRange(first, second);
        db.Stores.AddRange(firstStore, secondStore);
        db.Warehouses.AddRange(
            firstWarehouse, secondWarehouse);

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
                    first.Id,
                    role,
                    probeFactory);

            var client = session.Client;

            await session.RefreshAntiforgeryAsync();

            var headers = client.DefaultRequestHeaders;

            var organizationId =
                scenario == "foreign-organization"
                    ? second.Id
                    : first.Id;

            var storeId = scenario switch
            {
                "foreign-store" => secondStore.Id,
                "foreign-both" => secondStore.Id,
                "unknown-store" => Guid.NewGuid(),
                "empty-store" => Guid.Empty,
                _ => firstStore.Id
            };

            var warehouseId = scenario switch
            {
                "foreign-warehouse" => secondWarehouse.Id,
                "foreign-both" => secondWarehouse.Id,
                "unknown-warehouse" => Guid.NewGuid(),
                "empty-warehouse" => Guid.Empty,
                _ => firstWarehouse.Id
            };

            var csrfHeader =
                AntiforgeryTokenService.RequestHeaderName;

            switch (scenario)
            {
                case "anonymous":
                    headers.Remove("Cookie");
                    headers.Remove(csrfHeader);
                    break;

                case "missing-csrf":
                    headers.Remove(csrfHeader);
                    break;

                case "invalid-csrf":
                    headers.Remove(csrfHeader);
                    headers.TryAddWithoutValidation(
                        csrfHeader, "invalid-token");
                    break;

                case "duplicate-csrf":
                    headers.TryAddWithoutValidation(
                        csrfHeader, "duplicate-token");
                    break;

                case "missing-csrf-cookie":
                    var cookies = string.Join(
                        "; ",
                        headers.GetValues("Cookie")
                            .SelectMany(x => x.Split(';'))
                            .Select(x => x.Trim())
                            .Where(x => !x.StartsWith(
                                "__Host-StockGuard.Antiforgery=",
                                StringComparison.Ordinal)));

                    headers.Remove("Cookie");
                    headers.TryAddWithoutValidation(
                        "Cookie", cookies);
                    break;

                case "cross-site":
                case "same-site":
                    headers.Remove("Sec-Fetch-Site");
                    headers.TryAddWithoutValidation(
                        "Sec-Fetch-Site", scenario);
                    break;

                case "revoked-membership":
                    await db.OrganizationMemberships
                        .Where(x => x.UserId == session.UserId &&
                                    x.OrganizationId == first.Id)
                        .ExecuteUpdateAsync(setters =>
                            setters.SetProperty(
                                x => x.IsActive, false));
                    break;

                case "inactive-organization":
                    await db.Organizations
                        .Where(x => x.Id == first.Id)
                        .ExecuteUpdateAsync(setters =>
                            setters.SetProperty(
                                x => x.IsActive, false));
                    break;

                case "foreign-session-csrf":
                    await using (var other =
                        await AuthenticatedTestSession.CreateAsync(
                            _factory,
                            first.Id,
                            OrganizationRole.Owner,
                            probeFactory))
                    {
                        await other.RefreshAntiforgeryAsync();

                        var foreignToken =
                            other.Client.DefaultRequestHeaders
                                .GetValues(csrfHeader)
                                .Single();

                        headers.Remove(csrfHeader);
                        headers.TryAddWithoutValidation(
                            csrfHeader, foreignToken);
                    }
                    break;
            }

            var root =
                $"/api/test-only/organizations/{organizationId:D}";

            var resourceRoute =
                $"{root}/stores/{storeId:D}/warehouses/{warehouseId:D}/audit";

            using var response = await client.PostAsync(
                resourceRoute, null);

            Assert.Equal(
                (HttpStatusCode)expectedStatus,
                response.StatusCode);

            if (scenario is "owner" or "admin" or "analyst")
            {
                async Task AssertVerifiedIdentityAsync(
                    HttpResponseMessage message)
                {
                    using var document =
                        System.Text.Json.JsonDocument.Parse(
                            await message.Content.ReadAsStringAsync());

                    var rootElement = document.RootElement;

                    Assert.Equal(
                        session.UserId,
                        rootElement.GetProperty("verifiedUserId").GetGuid());

                    Assert.Equal(
                        session.SessionId,
                        rootElement.GetProperty("verifiedSessionId").GetGuid());

                    Assert.Equal(
                        first.Id,
                        rootElement.GetProperty("verifiedOrganizationId").GetGuid());

                    Assert.Equal(
                        role.ToString(),
                        rootElement.GetProperty("verifiedRole").GetString());
                }

                await AssertVerifiedIdentityAsync(response);
                using var comparison =
                    await client.PostAsync(
                        $"{root}/compare", null);

                Assert.Equal(
                    HttpStatusCode.OK,
                    comparison.StatusCode);

                await AssertVerifiedIdentityAsync(comparison);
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

            var ids = new[] { first.Id, second.Id };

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
