using System.Net;
using System.Text;
using Microsoft.AspNetCore.Mvc.Testing;
using StockGuard.Infrastructure.Data.Entities;
using Xunit;

namespace StockGuard.Tests.Http;

[Trait("Category", "Integration")]
public sealed class AuditEndpointSecurityTests
    : IClassFixture<StockGuardApiFactory>
{
    private readonly StockGuardApiFactory _factory;

    public AuditEndpointSecurityTests(
        StockGuardApiFactory factory)
    {
        _factory = factory;
        _factory.VerifyDatabaseIsolation();
    }

    [Theory]
    [InlineData("compare", "anonymous", 401)]
    [InlineData("compare", "viewer", 403)]
    [InlineData("compare", "missing-csrf", 403)]
    [InlineData("compare", "invalid-csrf", 403)]
    [InlineData("compare", "cross-site", 403)]
    [InlineData("compare", "authorized", 400)]
    [InlineData("save", "anonymous", 401)]
    [InlineData("save", "viewer", 403)]
    [InlineData("save", "missing-csrf", 403)]
    [InlineData("save", "invalid-csrf", 403)]
    [InlineData("save", "cross-site", 403)]
    [InlineData("save", "authorized", 400)]
    [InlineData("upload", "anonymous", 401)]
    [InlineData("upload", "viewer", 403)]
    [InlineData("upload", "missing-csrf", 403)]
    [InlineData("upload", "invalid-csrf", 403)]
    [InlineData("upload", "cross-site", 403)]
    [InlineData("upload", "authorized", 400)]
    public async Task InvalidBody_EnforcesSecurityFirst(
        string operation,
        string scenario,
        int expectedStatus)
    {
        var route = operation switch
        {
            "compare" => AuthenticatedAuditTestSession.CompareRoute,
            "save" => AuthenticatedAuditTestSession.SaveRoute,
            "upload" => AuthenticatedAuditTestSession.UploadRoute,
            _ => throw new ArgumentOutOfRangeException(
                nameof(operation))
        };

        if (scenario == "anonymous")
        {
            using var anonymous = _factory.CreateClient(
                new WebApplicationFactoryClientOptions
                {
                    BaseAddress = new Uri("https://localhost"),
                    AllowAutoRedirect = false,
                    HandleCookies = false
                });

            await AssertResponseAsync(
                anonymous, route, operation, expectedStatus);

            return;
        }

        var role = scenario == "viewer"
            ? OrganizationRole.Viewer
            : OrganizationRole.Owner;

        await using var session =
            await AuthenticatedAuditTestSession.CreateAsync(
                _factory, role: role);

        var client = session.Client;
        var headers = client.DefaultRequestHeaders;

        switch (scenario)
        {
            case "missing-csrf":
                headers.Remove("X-XSRF-TOKEN");
                break;

            case "invalid-csrf":
                headers.Remove("X-XSRF-TOKEN");
                headers.TryAddWithoutValidation(
                    "X-XSRF-TOKEN", "invalid-token");
                break;

            case "cross-site":
                headers.Remove("Sec-Fetch-Site");
                headers.TryAddWithoutValidation(
                    "Sec-Fetch-Site", "cross-site");
                break;
        }

        await AssertResponseAsync(
            client, route, operation, expectedStatus);
    }

    private static async Task AssertResponseAsync(
        HttpClient client,
        string route,
        string operation,
        int expectedStatus)
    {
        using HttpContent content =
            operation == "upload"
                ? new MultipartFormDataContent()
                : new StringContent(
                    "{ invalid-json",
                    Encoding.UTF8,
                    "application/json");

        using var response = await client.PostAsync(
            route, content);

        Assert.Equal(
            (HttpStatusCode)expectedStatus,
            response.StatusCode);

        Assert.True(
            response.Headers.CacheControl?.NoStore == true,
            "Audit responses must not be cached.");
    }
}
