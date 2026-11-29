using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using StockGuard.Api.Services.Auth;
using Xunit;

namespace StockGuard.Tests.Http;

public sealed class AntiforgerySecurityTests
    : IClassFixture<StockGuardApiFactory>
{
    private readonly StockGuardApiFactory _factory;

    private const string CookieName =
        "__Host-StockGuard.Antiforgery";

    public AntiforgerySecurityTests(
        StockGuardApiFactory factory)
    {
        _factory = factory;
    }

    private static DefaultHttpContext CreateContext(
        IServiceProvider services,
        string method = "POST",
        bool https = true)
    {
        var context = new DefaultHttpContext
        {
            RequestServices = services
        };

        context.Request.Scheme =
            https ? "https" : "http";

        context.Request.Method = method;

        return context;
    }

    private (string Cookie, string Request) GenerateTokens()
    {
        using var scope =
            _factory.Services.CreateScope();

        var context = CreateContext(
            scope.ServiceProvider,
            "GET");

        var antiforgery = scope.ServiceProvider
            .GetRequiredService<IAntiforgery>();

        var tokens = antiforgery.GetTokens(context);

        Assert.False(
            string.IsNullOrWhiteSpace(tokens.CookieToken));

        Assert.False(
            string.IsNullOrWhiteSpace(tokens.RequestToken));

        return (
            tokens.CookieToken!,
            tokens.RequestToken!
        );
    }

    private async Task<bool> ValidateAsync(
        string? cookie,
        string? token,
        string method = "POST",
        bool https = true)
    {
        using var scope =
            _factory.Services.CreateScope();

        var context = CreateContext(
            scope.ServiceProvider,
            method,
            https);

        if (cookie is not null)
        {
            context.Request.Headers["Cookie"] =
                $"{CookieName}={cookie}";
        }

        if (token is not null)
        {
            context.Request.Headers[
                AntiforgeryTokenService.RequestHeaderName
            ] = token;
        }

        var service = scope.ServiceProvider
            .GetRequiredService<AntiforgeryValidationService>();

        return await service.ValidateAsync(context);
    }

    [Theory]
    [InlineData("POST")]
    [InlineData("PUT")]
    [InlineData("PATCH")]
    [InlineData("DELETE")]
    public async Task ValidTokenPair_IsAccepted(
        string method)
    {
        var tokens = GenerateTokens();

        Assert.True(
            await ValidateAsync(
                tokens.Cookie,
                tokens.Request,
                method));
    }

    [Theory]
    [InlineData("GET")]
    [InlineData("HEAD")]
    [InlineData("OPTIONS")]
    public async Task SafeMethod_DoesNotRequireToken(
        string method)
    {
        Assert.True(
            await ValidateAsync(null, null, method));
    }

    [Theory]
    [InlineData("POST")]
    [InlineData("PUT")]
    [InlineData("PATCH")]
    [InlineData("DELETE")]
    public async Task UnsafeMethod_RequiresToken(
        string method)
    {
        Assert.False(
            await ValidateAsync(null, null, method));
    }

    [Fact]
    public async Task MissingCookie_IsRejected()
    {
        var tokens = GenerateTokens();

        Assert.False(
            await ValidateAsync(null, tokens.Request));
    }

    [Fact]
    public async Task MissingHeader_IsRejected()
    {
        var tokens = GenerateTokens();

        Assert.False(
            await ValidateAsync(tokens.Cookie, null));
    }

    [Fact]
    public async Task InvalidCookie_IsRejected()
    {
        var tokens = GenerateTokens();

        Assert.False(
            await ValidateAsync(
                "invalid-cookie",
                tokens.Request));
    }

    [Fact]
    public async Task InvalidRequestToken_IsRejected()
    {
        var tokens = GenerateTokens();

        Assert.False(
            await ValidateAsync(
                tokens.Cookie,
                "invalid-request-token"));
    }

    [Fact]
    public async Task MismatchedTokenPair_IsRejected()
    {
        var first = GenerateTokens();
        var second = GenerateTokens();

        Assert.False(
            await ValidateAsync(
                first.Cookie,
                second.Request));

        Assert.False(
            await ValidateAsync(
                second.Cookie,
                first.Request));
    }

    [Fact]
    public async Task SwappedTokenTypes_AreRejected()
    {
        var tokens = GenerateTokens();

        Assert.False(
            await ValidateAsync(
                tokens.Request,
                tokens.Cookie));
    }

    [Fact]
    public async Task ValidTokensOverHttp_AreRejected()
    {
        var tokens = GenerateTokens();

        Assert.False(
            await ValidateAsync(
                tokens.Cookie,
                tokens.Request,
                https: false));
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("token with spaces")]
    [InlineData("first,second")]
    [InlineData("token\tvalue")]
    public async Task MalformedHeader_IsRejected(
        string token)
    {
        var tokens = GenerateTokens();

        Assert.False(
            await ValidateAsync(tokens.Cookie, token));
    }

    [Fact]
    public async Task OversizedHeader_IsRejected()
    {
        var tokens = GenerateTokens();

        Assert.False(
            await ValidateAsync(
                tokens.Cookie,
                new string('A', 4097)));
    }

    [Fact]
    public async Task DuplicateHeaders_AreRejected()
    {
        var tokens = GenerateTokens();

        using var scope =
            _factory.Services.CreateScope();

        var context = CreateContext(
            scope.ServiceProvider);

        context.Request.Headers["Cookie"] =
            $"{CookieName}={tokens.Cookie}";

        context.Request.Headers[
            AntiforgeryTokenService.RequestHeaderName
        ] = new Microsoft.Extensions.Primitives.StringValues(
            new[] { tokens.Request, tokens.Request });

        var service = scope.ServiceProvider
            .GetRequiredService<AntiforgeryValidationService>();

        Assert.False(
            await service.ValidateAsync(context));
    }

    [Fact]
    public async Task CancelledRequest_ThrowsCancellation()
    {
        using var scope =
            _factory.Services.CreateScope();

        using var cancellation =
            new CancellationTokenSource();

        cancellation.Cancel();

        var context = CreateContext(
            scope.ServiceProvider);

        context.RequestAborted =
            cancellation.Token;

        var service = scope.ServiceProvider
            .GetRequiredService<AntiforgeryValidationService>();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => service.ValidateAsync(context));
    }
}
