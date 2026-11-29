using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace StockGuard.Tests.Http;

public sealed class AuthenticationRateLimitingTests
    : IClassFixture<StockGuardApiFactory>
{
    private readonly StockGuardApiFactory _factory;

    public AuthenticationRateLimitingTests(
        StockGuardApiFactory factory)
    {
        _factory = factory;
    }

    private WebApplicationFactory<Program> CreateFactory()
    {
        return _factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(
                    new Dictionary<string, string?>
                    {
                        ["Authentication:RateLimiting:UseProductionLimitsInTesting"] = "true",
                        ["Authentication:RateLimiting:WindowSeconds"] = "60",
                        ["Authentication:RateLimiting:LoginLimit"] = "2",
                        ["Authentication:RateLimiting:CurrentUserLimit"] = "2",
                        ["Authentication:RateLimiting:AntiforgeryLimit"] = "2"
                    });
            });
        });
    }

    private static HttpClient CreateClient(
        WebApplicationFactory<Program> factory)
    {
        return factory.CreateClient(
            new WebApplicationFactoryClientOptions
            {
                BaseAddress = new Uri("https://localhost"),
                AllowAutoRedirect = false,
                HandleCookies = false
            });
    }

    [Fact]
    public async Task ExcessiveRequests_AreRejected()
    {
        using var factory = CreateFactory();
        using var client = CreateClient(factory);

        for (var i = 0; i < 2; i++)
        {
            using var response =
                await client.GetAsync("/api/auth/me");

            Assert.Equal(
                HttpStatusCode.Unauthorized,
                response.StatusCode);
        }

        using var rejected =
            await client.GetAsync("/api/auth/me");

        Assert.Equal(
            HttpStatusCode.TooManyRequests,
            rejected.StatusCode);

        Assert.True(
            rejected.Headers.CacheControl?.NoStore == true);

        Assert.NotNull(rejected.Headers.RetryAfter);

        Assert.False(
            rejected.Headers.Contains("Set-Cookie"));
    }

    [Fact]
    public async Task EndpointLimits_AreIndependent()
    {
        using var factory = CreateFactory();
        using var client = CreateClient(factory);

        for (var i = 0; i < 3; i++)
        {
            using var response =
                await client.GetAsync("/api/auth/me");
        }

        using var rejected =
            await client.GetAsync("/api/auth/me");

        Assert.Equal(
            HttpStatusCode.TooManyRequests,
            rejected.StatusCode);

        using var allowed =
            await client.GetAsync("/api/auth/antiforgery");

        Assert.Equal(
            HttpStatusCode.NoContent,
            allowed.StatusCode);
    }

    [Fact]
    public async Task SpoofedForwardingHeaders_CannotBypassLimit()
    {
        using var factory = CreateFactory();
        using var client = CreateClient(factory);

        for (var i = 0; i < 4; i++)
        {
            using var request = new HttpRequestMessage(
                HttpMethod.Get,
                "/api/auth/me");

            request.Headers.TryAddWithoutValidation(
                "X-Forwarded-For",
                $"192.0.2.{i + 1}");

            request.Headers.TryAddWithoutValidation(
                "X-Real-IP",
                $"198.51.100.{i + 1}");

            using var response =
                await client.SendAsync(request);

            Assert.Equal(
                i < 2
                    ? HttpStatusCode.Unauthorized
                    : HttpStatusCode.TooManyRequests,
                response.StatusCode);
        }
    }

    [Fact]
    public async Task HealthEndpoint_RemainsAvailable()
    {
        using var factory = CreateFactory();
        using var client = CreateClient(factory);

        for (var i = 0; i < 4; i++)
        {
            using var response =
                await client.GetAsync("/api/auth/me");
        }

        for (var i = 0; i < 5; i++)
        {
            using var response =
                await client.GetAsync("/api/health");

            Assert.Equal(
                HttpStatusCode.OK,
                response.StatusCode);
        }
    }

    [Fact]
    public async Task RouteVariants_ShareRequestAllowance()
    {
        using var factory = CreateFactory();
        using var client = CreateClient(factory);

        using var first =
            await client.GetAsync("/api/auth/me");

        using var second =
            await client.GetAsync("/API/AUTH/ME");

        using var third =
            await client.GetAsync("/api/auth/me/");

        Assert.Equal(
            HttpStatusCode.Unauthorized,
            first.StatusCode);

        Assert.Equal(
            HttpStatusCode.Unauthorized,
            second.StatusCode);

        Assert.Equal(
            HttpStatusCode.TooManyRequests,
            third.StatusCode);
    }


    [Fact]
    public async Task LoginRequests_AreThrottled()
    {
        using var factory = CreateFactory();
        using var client = CreateClient(factory);

        for (var i = 0; i < 4; i++)
        {
            using var request = new HttpRequestMessage(
                HttpMethod.Post,
                "/api/auth/login");

            request.Content = new StringContent(
                """
                {
                    "email": "rate-limit@example.test",
                    "password": "security test passphrase",
                    "rememberMe": false
                }
                """,
                System.Text.Encoding.UTF8,
                "application/json");

            request.Headers.TryAddWithoutValidation(
                "Sec-Fetch-Site",
                "same-origin");

            using var response =
                await client.SendAsync(request);

            Assert.Equal(
                i < 2
                    ? HttpStatusCode.Forbidden
                    : HttpStatusCode.TooManyRequests,
                response.StatusCode);

            Assert.False(
                response.Headers.Contains("Set-Cookie"));
        }
    }

    [Fact]
    public async Task Allowance_RecoversAfterWindowExpires()
    {
        using var factory = _factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(
                    new Dictionary<string, string?>
                    {
                        ["Authentication:RateLimiting:UseProductionLimitsInTesting"] = "true",
                        ["Authentication:RateLimiting:WindowSeconds"] = "3",
                        ["Authentication:RateLimiting:CurrentUserLimit"] = "1"
                    });
            });
        });

        using var client = CreateClient(factory);

        using var first =
            await client.GetAsync("/api/auth/me");

        Assert.Equal(
            HttpStatusCode.Unauthorized,
            first.StatusCode);

        using var rejected =
            await client.GetAsync("/api/auth/me");

        Assert.Equal(
            HttpStatusCode.TooManyRequests,
            rejected.StatusCode);

        await Task.Delay(TimeSpan.FromSeconds(4));

        using var recovered =
            await client.GetAsync("/api/auth/me");

        Assert.Equal(
            HttpStatusCode.Unauthorized,
            recovered.StatusCode);
    }

    [Theory]
    [InlineData("WindowSeconds", "0")]
    [InlineData("WindowSeconds", "3601")]
    [InlineData("LoginLimit", "0")]
    [InlineData("LoginLimit", "-1")]
    [InlineData("LoginLimit", "100001")]
    public void InvalidConfiguration_RejectsStartup(
        string setting,
        string value)
    {
        using var factory = _factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(
                    new Dictionary<string, string?>
                    {
                        [$"Authentication:RateLimiting:{setting}"] = value
                    });
            });
        });

        var exception = Record.Exception(() =>
        {
            using var client = CreateClient(factory);
        });

        Assert.NotNull(exception);

        Assert.Contains(
            "Invalid authentication",
            exception.ToString());
    }

}
