using System.Reflection;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Net.Http.Headers;
using StockGuard.Api.Services.Auth;
using Xunit;

namespace StockGuard.Tests.Http;

public sealed class AntiforgeryCookieTests
    : IClassFixture<StockGuardApiFactory>
{
    private readonly StockGuardApiFactory _factory;

    private const string SecurityCookieName =
        "__Host-StockGuard.Antiforgery";

    public AntiforgeryCookieTests(
        StockGuardApiFactory factory)
    {
        _factory = factory;
    }

    private static DefaultHttpContext CreateContext(
        IServiceProvider services,
        bool https = true)
    {
        var context = new DefaultHttpContext
        {
            RequestServices = services
        };

        context.Request.Scheme =
            https ? "https" : "http";

        context.Request.Method = "GET";

        return context;
    }

    private static void Invoke(
        AntiforgeryTokenService service,
        string methodName,
        HttpContext context)
    {
        var method = typeof(AntiforgeryTokenService)
            .GetMethod(
                methodName,
                BindingFlags.Instance |
                BindingFlags.NonPublic);

        Assert.NotNull(method);

        method.Invoke(service, new object[] { context });
    }

    private static SetCookieHeaderValue GetCookie(
        HttpContext context,
        string name)
    {
        var cookies = SetCookieHeaderValue.ParseList(
            context.Response.Headers["Set-Cookie"].Select(value => value ?? throw new InvalidOperationException("Null cookie header.")).ToArray());

        return Assert.Single(
            cookies,
            cookie => cookie.Name.ToString() == name);
    }

    private DefaultHttpContext IssueTokens()
    {
        using var scope =
            _factory.Services.CreateScope();

        var context = CreateContext(
            scope.ServiceProvider);

        var service = scope.ServiceProvider
            .GetRequiredService<AntiforgeryTokenService>();

        Invoke(service, "Issue", context);

        return context;
    }

    [Fact]
    public void Issue_CreatesTwoDistinctCookies()
    {
        var context = IssueTokens();

        Assert.Equal(
            2,
            context.Response.Headers["Set-Cookie"].Count);

        var security = GetCookie(
            context, SecurityCookieName);

        var request = GetCookie(
            context,
            AntiforgeryTokenService.RequestCookieName);

        Assert.False(
            string.IsNullOrWhiteSpace(
                security.Value.ToString()));

        Assert.False(
            string.IsNullOrWhiteSpace(
                request.Value.ToString()));

        Assert.NotEqual(
            security.Value.ToString(),
            request.Value.ToString());
    }

    [Fact]
    public void SecurityCookie_IsHttpOnly()
    {
        var cookie = GetCookie(
            IssueTokens(), SecurityCookieName);

        Assert.True(cookie.HttpOnly);
    }

    [Fact]
    public void RequestCookie_IsReadableByAngular()
    {
        var cookie = GetCookie(
            IssueTokens(),
            AntiforgeryTokenService.RequestCookieName);

        Assert.False(cookie.HttpOnly);
    }

    [Theory]
    [InlineData(SecurityCookieName)]
    [InlineData("XSRF-TOKEN")]
    public void IssuedCookie_RequiresHttps(
        string name)
    {
        var cookie = GetCookie(IssueTokens(), name);

        Assert.True(cookie.Secure);
    }

    [Theory]
    [InlineData(SecurityCookieName)]
    [InlineData("XSRF-TOKEN")]
    public void IssuedCookie_UsesStrictSameSite(
        string name)
    {
        var cookie = GetCookie(IssueTokens(), name);

        Assert.Equal(
            Microsoft.Net.Http.Headers.SameSiteMode.Strict,
            cookie.SameSite);
    }

    [Theory]
    [InlineData(SecurityCookieName)]
    [InlineData("XSRF-TOKEN")]
    public void IssuedCookie_IsHostOnly(
        string name)
    {
        var cookie = GetCookie(IssueTokens(), name);

        Assert.False(cookie.Domain.HasValue);

        Assert.Equal("/", cookie.Path.ToString());
    }

    [Theory]
    [InlineData(SecurityCookieName)]
    [InlineData("XSRF-TOKEN")]
    public void IssuedCookie_IsSessionCookie(
        string name)
    {
        var cookie = GetCookie(IssueTokens(), name);

        Assert.Null(cookie.Expires);
        Assert.Null(cookie.MaxAge);
    }

    [Fact]
    public void Issue_PreventsCaching()
    {
        var context = IssueTokens();

        Assert.Equal(
            "no-store",
            context.Response.Headers["Cache-Control"].ToString());

        Assert.Equal(
            "no-cache",
            context.Response.Headers["Pragma"].ToString());
    }

    [Theory]
    [InlineData("Issue")]
    [InlineData("Clear")]
    public void InsecureRequest_IsRejected(
        string method)
    {
        using var scope =
            _factory.Services.CreateScope();

        var context = CreateContext(
            scope.ServiceProvider,
            https: false);

        var service = scope.ServiceProvider
            .GetRequiredService<AntiforgeryTokenService>();

        var exception =
            Assert.Throws<TargetInvocationException>(
                () => Invoke(service, method, context));

        Assert.IsType<InvalidOperationException>(
            exception.InnerException);

        Assert.Equal(
            0,
            context.Response.Headers["Set-Cookie"].Count);
    }

    [Fact]
    public void Clear_ExpiresRequestCookie()
    {
        using var scope =
            _factory.Services.CreateScope();

        var context = CreateContext(
            scope.ServiceProvider);

        var service = scope.ServiceProvider
            .GetRequiredService<AntiforgeryTokenService>();

        Invoke(service, "Clear", context);

        var cookie = GetCookie(
            context,
            AntiforgeryTokenService.RequestCookieName);

        Assert.NotNull(cookie.Expires);

        Assert.True(
            cookie.Expires.Value < DateTimeOffset.UtcNow);

        Assert.True(cookie.Secure);
        Assert.False(cookie.HttpOnly);

        Assert.Equal("/", cookie.Path.ToString());

        Assert.False(cookie.Domain.HasValue);

        Assert.Equal(
            Microsoft.Net.Http.Headers.SameSiteMode.Strict,
            cookie.SameSite);

        Assert.Equal(
            1,
            context.Response.Headers["Set-Cookie"].Count);
    }

    [Fact]
    public void Clear_PreventsCaching()
    {
        using var scope =
            _factory.Services.CreateScope();

        var context = CreateContext(
            scope.ServiceProvider);

        var service = scope.ServiceProvider
            .GetRequiredService<AntiforgeryTokenService>();

        Invoke(service, "Clear", context);

        Assert.Equal(
            "no-store",
            context.Response.Headers["Cache-Control"].ToString());

        Assert.Equal(
            "no-cache",
            context.Response.Headers["Pragma"].ToString());
    }

    [Fact]
    public void CancelledIssuance_ProducesNoCookies()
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
            .GetRequiredService<AntiforgeryTokenService>();

        var exception =
            Assert.Throws<TargetInvocationException>(
                () => Invoke(service, "Issue", context));

        Assert.IsAssignableFrom<OperationCanceledException>(
            exception.InnerException);

        Assert.Equal(
            0,
            context.Response.Headers["Set-Cookie"].Count);
    }

    [Fact]
    public async Task IssuedCookies_PassRealValidation()
    {
        var issued = IssueTokens();

        var security = GetCookie(
            issued, SecurityCookieName);

        var request = GetCookie(
            issued,
            AntiforgeryTokenService.RequestCookieName);

        using var scope =
            _factory.Services.CreateScope();

        var context = CreateContext(
            scope.ServiceProvider);

        context.Request.Method = "POST";

        context.Request.Headers["Cookie"] =
            $"{SecurityCookieName}={security.Value}";

        context.Request.Headers[
            AntiforgeryTokenService.RequestHeaderName
        ] = request.Value.ToString();

        var validation = scope.ServiceProvider
            .GetRequiredService<AntiforgeryValidationService>();

        Assert.True(
            await validation.ValidateAsync(context));
    }
}
