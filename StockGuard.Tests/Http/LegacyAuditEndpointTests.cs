using System.Net;
using System.Text;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace StockGuard.Tests.Http;

[Trait("Category", "Integration")]
public sealed class LegacyAuditEndpointTests
    : IClassFixture<StockGuardApiFactory>
{
    private readonly StockGuardApiFactory _factory;

    public LegacyAuditEndpointTests(
        StockGuardApiFactory factory)
    {
        _factory = factory;
        _factory.VerifyDatabaseIsolation();
    }

    [Theory]
    [InlineData("/api/audits/compare", false)]
    [InlineData("/api/audits/compare", true)]
    [InlineData("/api/audits/save", false)]
    [InlineData("/api/audits/save", true)]
    [InlineData("/api/audits/upload", false)]
    [InlineData("/api/audits/upload", true)]
    public async Task LegacyEndpoint_ReturnsNotFound(
        string route,
        bool authenticated)
    {
        if (authenticated)
        {
            await using var session =
                await AuthenticatedAuditTestSession.CreateAsync(
                    _factory);

            await AssertRejectedAsync(
                session.Client, route);

            return;
        }

        using var client = _factory.CreateClient(
            new WebApplicationFactoryClientOptions
            {
                BaseAddress = new Uri("https://localhost"),
                AllowAutoRedirect = false,
                HandleCookies = false
            });

        await AssertRejectedAsync(client, route);
    }

    private static async Task AssertRejectedAsync(
        HttpClient client,
        string route)
    {
        using HttpContent content =
            route.EndsWith("/upload", StringComparison.Ordinal)
                ? new MultipartFormDataContent()
                : new StringContent(
                    "{}",
                    Encoding.UTF8,
                    "application/json");

        using var response = await client.PostAsync(
            route, content);

        Assert.Equal(
            HttpStatusCode.NotFound,
            response.StatusCode);
    }
}
