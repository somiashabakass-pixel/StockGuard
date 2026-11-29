using System.Security.Claims;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using StockGuard.Api.Services.Auth;
using Xunit;

namespace StockGuard.Tests.Http;

public sealed class AntiforgeryIdentityTests
    : IClassFixture<StockGuardApiFactory>
{
    private readonly StockGuardApiFactory _factory;

    private const string CookieName =
        "__Host-StockGuard.Antiforgery";

    public AntiforgeryIdentityTests(
        StockGuardApiFactory factory)
    {
        _factory = factory;
    }

    private static DefaultHttpContext CreateContext(
        IServiceProvider services,
        Guid? userId,
        string method,
        Guid? sessionId = null)
    {
        var context = new DefaultHttpContext
        {
            RequestServices = services
        };

        context.Request.Scheme = "https";
        context.Request.Method = method;

        if (userId.HasValue)
        {
            var claims = new[]
            {
                new Claim(
                    ClaimTypes.NameIdentifier,
                    userId.Value.ToString("D")),

                new Claim(
                    SessionAuthenticationHandler.SessionIdClaim,
                    (sessionId ?? userId.Value).ToString("D"))
            };

            context.User = new ClaimsPrincipal(
                new ClaimsIdentity(
                    claims,
                    SessionAuthenticationHandler.SchemeName));
        }

        return context;
    }

    private (string Cookie, string Request) GenerateTokens(
        Guid? userId,
        string? existingCookie = null,
        Guid? sessionId = null)
    {
        using var scope =
            _factory.Services.CreateScope();

        var context = CreateContext(
            scope.ServiceProvider,
            userId,
            "GET",
            sessionId);

        if (existingCookie is not null)
        {
            context.Request.Headers["Cookie"] =
                $"{CookieName}={existingCookie}";
        }

        var antiforgery = scope.ServiceProvider
            .GetRequiredService<IAntiforgery>();

        var tokens = antiforgery.GetTokens(context);

        var cookie = tokens.CookieToken ?? existingCookie;

        Assert.False(
            string.IsNullOrWhiteSpace(cookie));

        Assert.False(
            string.IsNullOrWhiteSpace(tokens.RequestToken));

        return (cookie!, tokens.RequestToken!);
    }

    private async Task<bool> ValidateAsync(
        Guid? userId,
        string cookie,
        string request,
        Guid? sessionId = null)
    {
        using var scope =
            _factory.Services.CreateScope();

        var context = CreateContext(
            scope.ServiceProvider,
            userId,
            "POST",
            sessionId);

        context.Request.Headers["Cookie"] =
            $"{CookieName}={cookie}";

        context.Request.Headers[
            AntiforgeryTokenService.RequestHeaderName
        ] = request;

        var validation = scope.ServiceProvider
            .GetRequiredService<AntiforgeryValidationService>();

        return await validation.ValidateAsync(context);
    }

    [Fact]
    public async Task SameCustomer_TokenIsAccepted()
    {
        var user = Guid.NewGuid();
        var tokens = GenerateTokens(user);

        Assert.True(
            await ValidateAsync(
                user,
                tokens.Cookie,
                tokens.Request));
    }

    [Fact]
    public async Task DifferentCustomer_TokenIsRejected()
    {
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();

        var tokens = GenerateTokens(first);

        Assert.True(
            await ValidateAsync(
                first,
                tokens.Cookie,
                tokens.Request));

        Assert.False(
            await ValidateAsync(
                second,
                tokens.Cookie,
                tokens.Request));
    }

    [Fact]
    public async Task AnonymousToken_IsRejectedAfterLogin()
    {
        var tokens = GenerateTokens(null);

        Assert.True(
            await ValidateAsync(
                null,
                tokens.Cookie,
                tokens.Request));

        Assert.False(
            await ValidateAsync(
                Guid.NewGuid(),
                tokens.Cookie,
                tokens.Request));
    }

    [Fact]
    public async Task AuthenticatedToken_IsRejectedAfterLogout()
    {
        var user = Guid.NewGuid();

        var tokens = GenerateTokens(user);

        Assert.True(
            await ValidateAsync(
                user,
                tokens.Cookie,
                tokens.Request));

        Assert.False(
            await ValidateAsync(
                null,
                tokens.Cookie,
                tokens.Request));
    }

    [Fact]
    public async Task RefreshAfterLogin_ProducesValidToken()
    {
        var anonymous = GenerateTokens(null);

        var user = Guid.NewGuid();

        var authenticated = GenerateTokens(
            user,
            anonymous.Cookie);

        Assert.Equal(
            anonymous.Cookie,
            authenticated.Cookie);

        Assert.True(
            await ValidateAsync(
                user,
                authenticated.Cookie,
                authenticated.Request));

        Assert.False(
            await ValidateAsync(
                user,
                anonymous.Cookie,
                anonymous.Request));
    }

    [Fact]
    public async Task RefreshAfterLogout_ProducesValidAnonymousToken()
    {
        var user = Guid.NewGuid();

        var authenticated = GenerateTokens(user);

        var anonymous = GenerateTokens(
            null,
            authenticated.Cookie);

        Assert.True(
            await ValidateAsync(
                null,
                anonymous.Cookie,
                anonymous.Request));

        Assert.False(
            await ValidateAsync(
                null,
                authenticated.Cookie,
                authenticated.Request));
    }

    [Fact]
    public async Task AccountSwitch_RequiresNewRequestToken()
    {
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();

        var original = GenerateTokens(first);

        var replacement = GenerateTokens(
            second,
            original.Cookie);

        Assert.False(
            await ValidateAsync(
                second,
                original.Cookie,
                original.Request));

        Assert.True(
            await ValidateAsync(
                second,
                replacement.Cookie,
                replacement.Request));

        Assert.False(
            await ValidateAsync(
                first,
                replacement.Cookie,
                replacement.Request));
    }

    [Fact]
    public async Task SeparateBrowserCookiePairs_AreNotInterchangeable()
    {
        var user = Guid.NewGuid();

        var first = GenerateTokens(user);
        var second = GenerateTokens(user);

        Assert.True(
            await ValidateAsync(
                user,
                first.Cookie,
                first.Request));

        Assert.True(
            await ValidateAsync(
                user,
                second.Cookie,
                second.Request));

        Assert.False(
            await ValidateAsync(
                user,
                first.Cookie,
                second.Request));

        Assert.False(
            await ValidateAsync(
                user,
                second.Cookie,
                first.Request));
    }

    [Fact]
    public async Task SameCustomer_NewSessionRejectsPreviousToken()
    {
        var user = Guid.NewGuid();

        var firstSession = Guid.NewGuid();
        var secondSession = Guid.NewGuid();

        var tokens = GenerateTokens(
            user,
            sessionId: firstSession);

        Assert.True(
            await ValidateAsync(
                user,
                tokens.Cookie,
                tokens.Request,
                firstSession));

        Assert.False(
            await ValidateAsync(
                user,
                tokens.Cookie,
                tokens.Request,
                secondSession));
    }
}
