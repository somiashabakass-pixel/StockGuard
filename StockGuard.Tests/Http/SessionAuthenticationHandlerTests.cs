using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using StockGuard.Api.Services.Auth;
using Xunit;

namespace StockGuard.Tests.Http;

public sealed class SessionAuthenticationHandlerTests
    : IClassFixture<StockGuardApiFactory>
{
    private readonly StockGuardApiFactory _factory;

    public SessionAuthenticationHandlerTests(
        StockGuardApiFactory factory)
    {
        _factory = factory;
    }

    private static DefaultHttpContext CreateContext(
        IServiceProvider services,
        bool https = true,
        string? token = null)
    {
        var context = new DefaultHttpContext
        {
            RequestServices = services
        };

        context.Request.Scheme =
            https ? "https" : "http";

        if (token is not null)
        {
            context.Request.Headers["Cookie"] =
                $"{SessionCookieService.CookieName}={token}";
        }

        return context;
    }

    [Fact]
    public async Task AuthenticationScheme_IsRegistered()
    {
        using var scope =
            _factory.Services.CreateScope();

        var provider = scope.ServiceProvider
            .GetRequiredService<IAuthenticationSchemeProvider>();

        var scheme = await provider.GetSchemeAsync(
            SessionAuthenticationHandler.SchemeName);

        Assert.NotNull(scheme);

        Assert.Equal(
            typeof(SessionAuthenticationHandler),
            scheme.HandlerType);
    }

    [Fact]
    public async Task MissingCookie_ReturnsNoResult()
    {
        using var scope =
            _factory.Services.CreateScope();

        var context = CreateContext(
            scope.ServiceProvider);

        var result = await context.AuthenticateAsync(
            SessionAuthenticationHandler.SchemeName);

        Assert.False(result.Succeeded);
        Assert.True(result.None);
        Assert.Null(result.Principal);
    }

    [Theory]
    [InlineData("invalid")]
    [InlineData("123")]
    [InlineData("not-a-valid-session-token")]
    public async Task MalformedCookie_IsRejected(
        string token)
    {
        using var scope =
            _factory.Services.CreateScope();

        var context = CreateContext(
            scope.ServiceProvider,
            token: token);

        var result = await context.AuthenticateAsync(
            SessionAuthenticationHandler.SchemeName);

        Assert.False(result.Succeeded);
        Assert.NotNull(result.Failure);
        Assert.Null(result.Principal);

        Assert.Equal(
            "Invalid session.",
            result.Failure.Message);
    }

    [Fact]
    public async Task UnknownToken_IsRejected()
    {
        using var scope =
            _factory.Services.CreateScope();

        var generator = scope.ServiceProvider
            .GetRequiredService<SessionTokenGenerator>();

        var token = generator.GenerateToken();

        var context = CreateContext(
            scope.ServiceProvider,
            token: token);

        var result = await context.AuthenticateAsync(
            SessionAuthenticationHandler.SchemeName);

        Assert.False(result.Succeeded);
        Assert.NotNull(result.Failure);
        Assert.Null(result.Principal);
    }

    [Fact]
    public async Task InsecureHttp_DoesNotAuthenticate()
    {
        using var scope =
            _factory.Services.CreateScope();

        var context = CreateContext(
            scope.ServiceProvider,
            https: false,
            token: "invalid-token");

        var result = await context.AuthenticateAsync(
            SessionAuthenticationHandler.SchemeName);

        Assert.False(result.Succeeded);
        Assert.True(result.None);
        Assert.Null(result.Principal);
    }

    [Fact]
    public async Task Challenge_ReturnsUnauthorized()
    {
        using var scope =
            _factory.Services.CreateScope();

        var context = CreateContext(
            scope.ServiceProvider);

        await context.ChallengeAsync(
            SessionAuthenticationHandler.SchemeName);

        Assert.Equal(
            StatusCodes.Status401Unauthorized,
            context.Response.StatusCode);

        Assert.Equal(
            "no-store",
            context.Response.Headers["Cache-Control"].ToString());

        Assert.False(
            context.Response.Headers.ContainsKey("Location"));
    }

    [Fact]
    public async Task Forbid_ReturnsForbidden()
    {
        using var scope =
            _factory.Services.CreateScope();

        var context = CreateContext(
            scope.ServiceProvider);

        await context.ForbidAsync(
            SessionAuthenticationHandler.SchemeName);

        Assert.Equal(
            StatusCodes.Status403Forbidden,
            context.Response.StatusCode);

        Assert.Equal(
            "no-store",
            context.Response.Headers["Cache-Control"].ToString());

        Assert.False(
            context.Response.Headers.ContainsKey("Location"));
    }

    [Fact]
    public async Task CancelledRequest_IsRejected()
    {
        using var scope =
            _factory.Services.CreateScope();

        using var cancellation =
            new CancellationTokenSource();

        cancellation.Cancel();

        var context = CreateContext(
            scope.ServiceProvider);

        context.RequestAborted = cancellation.Token;

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            async () =>
            {
                await context.AuthenticateAsync(
                    SessionAuthenticationHandler.SchemeName);
            });
    }
}
