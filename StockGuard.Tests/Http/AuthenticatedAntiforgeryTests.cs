using System.Net;
using Microsoft.EntityFrameworkCore;
using StockGuard.Api.Services.Auth;
using StockGuard.Infrastructure.Data.Entities;
using StockGuard.Tests.Integration;
using Xunit;

namespace StockGuard.Tests.Http;

public sealed class AuthenticatedAntiforgeryTests
    : IClassFixture<StockGuardApiFactory>
{
    private readonly StockGuardApiFactory _factory;

    public AuthenticatedAntiforgeryTests(
        StockGuardApiFactory factory)
    {
        _factory = factory;
    }

    [Theory]
    [InlineData("initial-refresh")]
    [InlineData("repeated-refresh")]
    [InlineData("authenticated-renewal")]
    public async Task AntiforgeryHelper_PreservesSession(
        string scenario)
    {
        _factory.VerifyDatabaseIsolation();

        await using var db = TestDatabase.CreateContext();

        Assert.Equal(
            "stockguard_test",
            db.Database.GetDbConnection().Database);

        var organization = new Organization
        {
            Name = $"Csrf-Test-{Guid.NewGuid():N}"
        };

        db.Organizations.Add(organization);
        await db.SaveChangesAsync();

        try
        {
            await using var session =
                await AuthenticatedTestSession.CreateAsync(
                    _factory,
                    organization.Id);

            var client = session.Client;

            await session.RefreshAntiforgeryAsync();

            if (scenario == "repeated-refresh")
            {
                await session.RefreshAntiforgeryAsync();
            }

            var headers = client.DefaultRequestHeaders;

            Assert.True(headers.TryGetValues(
                "Cookie", out var cookieValues));

            var cookies = Assert.Single(cookieValues!);

            Assert.Contains(
                SessionCookieService.CookieName + "=",
                cookies);

            Assert.Contains(
                "__Host-StockGuard.Antiforgery=",
                cookies);

            Assert.Contains(
                AntiforgeryTokenService.RequestCookieName + "=",
                cookies);

            Assert.True(headers.TryGetValues(
                AntiforgeryTokenService.RequestHeaderName,
                out var tokenValues));

            var token = Assert.Single(tokenValues!);

            Assert.False(string.IsNullOrWhiteSpace(token));

            using var profile = await client.GetAsync(
                "/api/auth/me");

            Assert.Equal(HttpStatusCode.OK, profile.StatusCode);

            if (scenario == "authenticated-renewal")
            {
                using var renewal = await client.PostAsync(
                    "/api/auth/session/renew",
                    null);

                Assert.Equal(
                    HttpStatusCode.OK,
                    renewal.StatusCode);
            }
        }
        finally
        {
            await using var cleanup =
                TestDatabase.CreateContext();

            Assert.Equal(
                "stockguard_test",
                cleanup.Database.GetDbConnection().Database);

            await cleanup.Organizations
                .Where(x => x.Id == organization.Id)
                .ExecuteDeleteAsync();
        }
    }
}
