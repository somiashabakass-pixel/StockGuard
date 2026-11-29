using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Net.Http.Headers;
using StockGuard.Api.Services.Auth;
using Xunit;

namespace StockGuard.Tests.Http;

public sealed class AntiforgeryEndpointTests
    : IClassFixture<StockGuardApiFactory>
{
    private readonly StockGuardApiFactory _factory;

    private const string Endpoint =
        "/api/auth/antiforgery";

    public AntiforgeryEndpointTests(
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

    private static IList<SetCookieHeaderValue> GetCookies(
        HttpResponseMessage response)
    {
        if (!response.Headers.TryGetValues(
            "Set-Cookie",
            out var values))
        {
            return new List<SetCookieHeaderValue>();
        }

        return SetCookieHeaderValue.ParseList(
            values.ToArray());
    }

    [Fact]
    public async Task AnonymousHttpsRequest_ReturnsNoContent()
    {
        using var client = CreateClient();

        using var response =
            await client.GetAsync(Endpoint);

        Assert.Equal(
            HttpStatusCode.NoContent,
            response.StatusCode);

        Assert.Empty(
            await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task AnonymousRequest_IssuesBothCookies()
    {
        using var client = CreateClient();

        using var response =
            await client.GetAsync(Endpoint);

        Assert.Equal(
            HttpStatusCode.NoContent,
            response.StatusCode);

        var cookies = GetCookies(response);

        Assert.Equal(2, cookies.Count);

        Assert.Single(
            cookies,
            cookie => cookie.Name.ToString() ==
                "__Host-StockGuard.Antiforgery");

        Assert.Single(
            cookies,
            cookie => cookie.Name.ToString() ==
                AntiforgeryTokenService.RequestCookieName);
    }

    [Fact]
    public async Task SecurityCookie_IsProtected()
    {
        using var client = CreateClient();

        using var response =
            await client.GetAsync(Endpoint);

        var cookie = Assert.Single(
            GetCookies(response),
            item => item.Name.ToString() ==
                "__Host-StockGuard.Antiforgery");

        Assert.True(cookie.HttpOnly);
        Assert.True(cookie.Secure);

        Assert.Equal(
            Microsoft.Net.Http.Headers.SameSiteMode.Strict,
            cookie.SameSite);

        Assert.Equal("/", cookie.Path.ToString());

        Assert.False(cookie.Domain.HasValue);
    }

    [Fact]
    public async Task RequestCookie_IsReadableByAngular()
    {
        using var client = CreateClient();

        using var response =
            await client.GetAsync(Endpoint);

        var cookie = Assert.Single(
            GetCookies(response),
            item => item.Name.ToString() ==
                AntiforgeryTokenService.RequestCookieName);

        Assert.False(cookie.HttpOnly);
        Assert.True(cookie.Secure);

        Assert.Equal(
            Microsoft.Net.Http.Headers.SameSiteMode.Strict,
            cookie.SameSite);

        Assert.Equal("/", cookie.Path.ToString());

        Assert.False(cookie.Domain.HasValue);
    }

    [Fact]
    public async Task TokenResponse_IsNotCacheable()
    {
        using var client = CreateClient();

        using var response =
            await client.GetAsync(Endpoint);

        Assert.True(
            response.Headers.CacheControl?.NoStore == true);
    }

    [Fact]
    public async Task InsecureRequest_IsRejected()
    {
        using var client = CreateClient(false);

        using var response =
            await client.GetAsync(Endpoint);

        Assert.Equal(
            HttpStatusCode.BadRequest,
            response.StatusCode);

        Assert.Empty(GetCookies(response));
    }

    [Fact]
    public async Task MalformedSessionCookie_IsRejected()
    {
        using var client = CreateClient();

        using var request = new HttpRequestMessage(
            HttpMethod.Get,
            Endpoint);

        request.Headers.TryAddWithoutValidation(
            "Cookie",
            $"{SessionCookieService.CookieName}=invalid-session");

        using var response =
            await client.SendAsync(request);

        Assert.Equal(
            HttpStatusCode.Unauthorized,
            response.StatusCode);

        AssertRecoveryCookies(response);
    }

    [Fact]
    public async Task UnknownSessionCookie_IsRejected()
    {
        using var client = CreateClient();

        var token = new SessionTokenGenerator()
            .GenerateToken();

        using var request = new HttpRequestMessage(
            HttpMethod.Get,
            Endpoint);

        request.Headers.TryAddWithoutValidation(
            "Cookie",
            $"{SessionCookieService.CookieName}={token}");

        using var response =
            await client.SendAsync(request);

        Assert.Equal(
            HttpStatusCode.Unauthorized,
            response.StatusCode);

        AssertRecoveryCookies(response);
    }

    [Fact]
    public async Task PostRequest_IsNotAllowed()
    {
        using var client = CreateClient();

        using var response =
            await client.PostAsync(Endpoint, null);

        Assert.Equal(
            HttpStatusCode.MethodNotAllowed,
            response.StatusCode);

        Assert.Empty(GetCookies(response));
    }

    [Fact]
    public async Task ExistingSecurityCookie_CanBeReused()
    {
        using var client = CreateClient();

        using var first =
            await client.GetAsync(Endpoint);

        Assert.Equal(
            HttpStatusCode.NoContent,
            first.StatusCode);

        var securityCookie = Assert.Single(
            GetCookies(first),
            item => item.Name.ToString() ==
                "__Host-StockGuard.Antiforgery");

        using var request = new HttpRequestMessage(
            HttpMethod.Get,
            Endpoint);

        request.Headers.TryAddWithoutValidation(
            "Cookie",
            $"{securityCookie.Name}={securityCookie.Value}");

        using var second =
            await client.SendAsync(request);

        Assert.Equal(
            HttpStatusCode.NoContent,
            second.StatusCode);

        var refreshed = Assert.Single(
            GetCookies(second));

        Assert.Equal(
            AntiforgeryTokenService.RequestCookieName,
            refreshed.Name.ToString());

        Assert.False(
            string.IsNullOrWhiteSpace(
                refreshed.Value.ToString()));
    }

    private static void AssertRecoveryCookies(
        HttpResponseMessage response)
    {
        Assert.True(
            response.Headers.TryGetValues(
                "Set-Cookie",
                out var values));

        var cookies = Microsoft.Net.Http.Headers
            .SetCookieHeaderValue.ParseList(
                values!.ToArray());

        Assert.Equal(2, cookies.Count);

        var sessionCookie = Assert.Single(
            cookies,
            c => c.Name.ToString() ==
                "__Host-StockGuard.Session");

        var requestCookie = Assert.Single(
            cookies,
            c => c.Name.ToString() ==
                "XSRF-TOKEN");

        Assert.True(sessionCookie.HttpOnly);
        Assert.False(requestCookie.HttpOnly);

        foreach (var cookie in cookies)
        {
            Assert.True(cookie.Secure);
            Assert.Equal("/", cookie.Path.ToString());
            Assert.False(cookie.Domain.HasValue);

            Assert.True(
                string.IsNullOrEmpty(
                    cookie.Value.ToString()));

            Assert.True(
                (cookie.Expires.HasValue &&
                 cookie.Expires.Value <= DateTimeOffset.UtcNow) ||
                (cookie.MaxAge.HasValue &&
                 cookie.MaxAge.Value <= TimeSpan.Zero));
        }

        Assert.Equal(
            Microsoft.Net.Http.Headers.SameSiteMode.Lax,
            sessionCookie.SameSite);

        Assert.Equal(
            Microsoft.Net.Http.Headers.SameSiteMode.Strict,
            requestCookie.SameSite);

        Assert.True(
            response.Headers.CacheControl?.NoStore == true);
    }

    [Theory]
    [InlineData("cross-site")]
    [InlineData("same-site")]
    [InlineData("none")]
    [InlineData("invalid")]
    [InlineData("SAME-ORIGIN")]
    public async Task FetchMetadata_UnsafeOriginIsRejected(
        string fetchSite)
    {
        using var client = CreateClient();

        using var request = new HttpRequestMessage(
            HttpMethod.Get,
            Endpoint);

        request.Headers.TryAddWithoutValidation(
            "Sec-Fetch-Site",
            fetchSite);

        using var response =
            await client.SendAsync(request);

        Assert.Equal(
            HttpStatusCode.Forbidden,
            response.StatusCode);

        Assert.Empty(GetCookies(response));

        Assert.True(
            response.Headers.CacheControl?.NoStore == true);
    }

    [Theory]
    [InlineData("cross-site")]
    [InlineData("same-site")]
    [InlineData("none")]
    [InlineData("invalid")]
    [InlineData("SAME-ORIGIN")]
    public async Task FetchMetadata_UnsafeOriginCannotClearSession(
        string fetchSite)
    {
        using var client = CreateClient();

        using var request = new HttpRequestMessage(
            HttpMethod.Get,
            Endpoint);

        request.Headers.TryAddWithoutValidation(
            "Sec-Fetch-Site",
            fetchSite);

        request.Headers.TryAddWithoutValidation(
            "Cookie",
            "__Host-StockGuard.Session=invalid-session");

        using var response =
            await client.SendAsync(request);

        Assert.Equal(
            HttpStatusCode.Forbidden,
            response.StatusCode);

        Assert.Empty(GetCookies(response));
    }

    [Fact]
    public async Task FetchMetadata_SameOriginIsAllowed()
    {
        using var client = CreateClient();

        using var request = new HttpRequestMessage(
            HttpMethod.Get,
            Endpoint);

        request.Headers.TryAddWithoutValidation(
            "Sec-Fetch-Site",
            "same-origin");

        using var response =
            await client.SendAsync(request);

        Assert.Equal(
            HttpStatusCode.NoContent,
            response.StatusCode);

        Assert.Equal(2, GetCookies(response).Count);
    }

    [Fact]
    public async Task FetchMetadata_DuplicateValuesAreRejected()
    {
        using var client = CreateClient();

        using var request = new HttpRequestMessage(
            HttpMethod.Get,
            Endpoint);

        request.Headers.TryAddWithoutValidation(
            "Sec-Fetch-Site",
            new[] { "same-origin", "same-origin" });

        using var response =
            await client.SendAsync(request);

        Assert.Equal(
            HttpStatusCode.Forbidden,
            response.StatusCode);

        Assert.Empty(GetCookies(response));
    }

    [Fact]
    public async Task FetchMetadata_CombinedValuesAreRejected()
    {
        using var client = CreateClient();

        using var request = new HttpRequestMessage(
            HttpMethod.Get,
            Endpoint);

        request.Headers.TryAddWithoutValidation(
            "Sec-Fetch-Site",
            "same-origin,cross-site");

        using var response =
            await client.SendAsync(request);

        Assert.Equal(
            HttpStatusCode.Forbidden,
            response.StatusCode);

        Assert.Empty(GetCookies(response));
    }

    [Fact]
    public async Task SessionRecovery_SameOriginRetrySucceeds()
    {
        using var client = CreateClient();

        using var request = new HttpRequestMessage(
            HttpMethod.Get,
            Endpoint);

        request.Headers.TryAddWithoutValidation(
            "Sec-Fetch-Site",
            "same-origin");

        request.Headers.TryAddWithoutValidation(
            "Cookie",
            "__Host-StockGuard.Session=invalid-session");

        using var rejected =
            await client.SendAsync(request);

        Assert.Equal(
            HttpStatusCode.Unauthorized,
            rejected.StatusCode);

        AssertRecoveryCookies(rejected);

        using var retry = new HttpRequestMessage(
            HttpMethod.Get,
            Endpoint);

        retry.Headers.TryAddWithoutValidation(
            "Sec-Fetch-Site",
            "same-origin");

        using var recovered =
            await client.SendAsync(retry);

        Assert.Equal(
            HttpStatusCode.NoContent,
            recovered.StatusCode);

        var cookies = GetCookies(recovered);

        Assert.Equal(2, cookies.Count);

        Assert.Single(
            cookies,
            c => c.Name.ToString() ==
                "__Host-StockGuard.Antiforgery");

        Assert.Single(
            cookies,
            c => c.Name.ToString() == "XSRF-TOKEN");
    }

    [Fact]
    public async Task SessionRecovery_RepeatedInvalidSessionIsRejected()
    {
        using var client = CreateClient();

        for (var index = 0; index < 3; index++)
        {
            using var request = new HttpRequestMessage(
                HttpMethod.Get,
                Endpoint);

            request.Headers.TryAddWithoutValidation(
                "Sec-Fetch-Site",
                "same-origin");

            request.Headers.TryAddWithoutValidation(
                "Cookie",
                "__Host-StockGuard.Session=invalid-session");

            using var response =
                await client.SendAsync(request);

            Assert.Equal(
                HttpStatusCode.Unauthorized,
                response.StatusCode);

            AssertRecoveryCookies(response);
        }
    }
}
