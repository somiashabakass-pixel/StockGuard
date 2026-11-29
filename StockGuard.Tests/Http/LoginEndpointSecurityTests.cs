using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace StockGuard.Tests.Http;

public sealed class LoginEndpointSecurityTests
    : IClassFixture<StockGuardApiFactory>
{
    private readonly StockGuardApiFactory _factory;

    private const string Endpoint = "/api/auth/login";

    public LoginEndpointSecurityTests(
        StockGuardApiFactory factory)
    {
        _factory = factory;
    }

    private HttpClient CreateClient(bool https = true)
    {
        return _factory.CreateClient(
            new WebApplicationFactoryClientOptions
            {
                BaseAddress = new Uri(
                    https
                        ? "https://localhost"
                        : "http://localhost"),
                AllowAutoRedirect = false,
                HandleCookies = false
            });
    }

    private static HttpRequestMessage CreateRequest()
    {
        return new HttpRequestMessage(
            HttpMethod.Post,
            Endpoint)
        {
            Content = JsonContent.Create(new
            {
                email = "security-test@example.com",
                password = "security test passphrase",
                rememberMe = false
            })
        };
    }

    private static void AssertRejected(
        HttpResponseMessage response,
        HttpStatusCode expected)
    {
        Assert.Equal(expected, response.StatusCode);

        Assert.False(
            response.Headers.Contains("Set-Cookie"));

        Assert.True(
            response.Headers.CacheControl?.NoStore == true);
    }

    [Fact]
    public async Task MissingCsrfToken_IsRejected()
    {
        using var client = CreateClient();
        using var request = CreateRequest();

        using var response =
            await client.SendAsync(request);

        AssertRejected(
            response,
            HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task InvalidCsrfToken_IsRejected()
    {
        using var client = CreateClient();
        using var request = CreateRequest();

        request.Headers.TryAddWithoutValidation(
            "X-XSRF-TOKEN",
            "invalid-token");

        using var response =
            await client.SendAsync(request);

        AssertRejected(
            response,
            HttpStatusCode.Forbidden);
    }

    [Theory]
    [InlineData("cross-site")]
    [InlineData("same-site")]
    [InlineData("none")]
    [InlineData("invalid")]
    [InlineData("SAME-ORIGIN")]
    public async Task UnsafeOrigin_IsRejected(
        string fetchSite)
    {
        using var client = CreateClient();
        using var request = CreateRequest();

        request.Headers.TryAddWithoutValidation(
            "Sec-Fetch-Site",
            fetchSite);

        using var response =
            await client.SendAsync(request);

        AssertRejected(
            response,
            HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task DuplicateFetchMetadata_IsRejected()
    {
        using var client = CreateClient();
        using var request = CreateRequest();

        request.Headers.TryAddWithoutValidation(
            "Sec-Fetch-Site",
            new[] { "same-origin", "same-origin" });

        using var response =
            await client.SendAsync(request);

        AssertRejected(
            response,
            HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task InsecureRequest_IsRejected()
    {
        using var client = CreateClient(false);
        using var request = CreateRequest();

        using var response =
            await client.SendAsync(request);

        AssertRejected(
            response,
            HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task InvalidSession_IsRejected()
    {
        using var client = CreateClient();
        using var request = CreateRequest();

        request.Headers.TryAddWithoutValidation(
            "Cookie",
            "__Host-StockGuard.Session=invalid-session");

        using var response =
            await client.SendAsync(request);

        AssertRejected(
            response,
            HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task SameOriginWithoutCsrf_IsRejected()
    {
        using var client = CreateClient();
        using var request = CreateRequest();

        request.Headers.TryAddWithoutValidation(
            "Sec-Fetch-Site",
            "same-origin");

        using var response =
            await client.SendAsync(request);

        AssertRejected(
            response,
            HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task GetRequest_IsNotAllowed()
    {
        using var client = CreateClient();

        using var response =
            await client.GetAsync(Endpoint);

        Assert.Equal(
            HttpStatusCode.MethodNotAllowed,
            response.StatusCode);

        Assert.False(
            response.Headers.Contains("Set-Cookie"));
    }
}