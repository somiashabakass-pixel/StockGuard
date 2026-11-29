using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using StockGuard.Api.Services.Auth;
using System.Reflection;
using Xunit;

namespace StockGuard.Tests.Http;

public sealed class SessionCookieServiceTests
    : IClassFixture<StockGuardApiFactory>
{
    private readonly StockGuardApiFactory _factory;
    private readonly SessionCookieService _service = new();

    private const string TestToken =
        "test-session-cookie-token";

    public SessionCookieServiceTests(
        StockGuardApiFactory factory)
    {
        _factory = factory;
    }

    private static DefaultHttpContext CreateContext(
        bool https = true)
    {
        var context = new DefaultHttpContext();

        context.Request.Scheme =
            https ? "https" : "http";

        return context;
    }

    private object? Invoke(
        string name,
        params object?[] arguments)
    {
        var method = typeof(SessionCookieService)
            .GetMethod(
                name,
                BindingFlags.Instance |
                BindingFlags.NonPublic);

        Assert.NotNull(method);

        return method.Invoke(_service, arguments);
    }

    private void Write(
        DefaultHttpContext context,
        bool rememberMe = false)
    {
        Invoke(
            "Write",
            context.Response,
            TestToken,
            rememberMe,
            DateTimeOffset.UtcNow.AddHours(12));
    }

    private static string GetCookie(
        DefaultHttpContext context)
    {
        return Assert.Single(
            context.Response.Headers["Set-Cookie"])!;
    }

    [Fact]
    public void CookieService_IsRegistered()
    {
        using var scope =
            _factory.Services.CreateScope();

        Assert.NotNull(
            scope.ServiceProvider
                .GetRequiredService<SessionCookieService>());
    }

    [Fact]
    public void CookieName_UsesHostPrefix()
    {
        Assert.Equal(
            "__Host-StockGuard.Session",
            SessionCookieService.CookieName);
    }

    [Fact]
    public void Cookie_UsesHttpOnly()
    {
        var context = CreateContext();
        Write(context);

        Assert.Contains(
            "httponly",
            GetCookie(context).ToLowerInvariant());
    }

    [Fact]
    public void Cookie_UsesSecure()
    {
        var context = CreateContext();
        Write(context);

        Assert.Contains(
            "; secure",
            GetCookie(context).ToLowerInvariant());
    }

    [Fact]
    public void Cookie_UsesSameSiteLax()
    {
        var context = CreateContext();
        Write(context);

        Assert.Contains(
            "samesite=lax",
            GetCookie(context).ToLowerInvariant());
    }

    [Fact]
    public void Cookie_UsesRootPath()
    {
        var context = CreateContext();
        Write(context);

        Assert.Contains(
            "path=/",
            GetCookie(context).ToLowerInvariant());
    }

    [Fact]
    public void Cookie_DoesNotSpecifyDomain()
    {
        var context = CreateContext();
        Write(context);

        Assert.DoesNotContain(
            "domain=",
            GetCookie(context).ToLowerInvariant());
    }

    [Fact]
    public void StandardCookie_IsNotPersistent()
    {
        var context = CreateContext();
        Write(context);

        var cookie = GetCookie(context)
            .ToLowerInvariant();

        Assert.DoesNotContain("expires=", cookie);
        Assert.DoesNotContain("max-age=", cookie);
    }

    [Fact]
    public void RememberMeCookie_IsPersistent()
    {
        var context = CreateContext();
        Write(context, true);

        Assert.Contains(
            "expires=",
            GetCookie(context).ToLowerInvariant());
    }

    [Fact]
    public void Write_RejectsInsecureHttp()
    {
        var context = CreateContext(false);

        var exception =
            Assert.Throws<TargetInvocationException>(
                () => Write(context));

        Assert.IsType<InvalidOperationException>(
            exception.InnerException);

        Assert.Equal(0, context.Response.Headers["Set-Cookie"].Count);
    }

    [Fact]
    public void Read_ReturnsSessionToken()
    {
        var context = CreateContext();

        context.Request.Headers["Cookie"] =
            $"{SessionCookieService.CookieName}={TestToken}";

        Assert.Equal(
            TestToken,
            Invoke("Read", context.Request));
    }

    [Fact]
    public void Read_RejectsInsecureHttp()
    {
        var context = CreateContext(false);

        context.Request.Headers["Cookie"] =
            $"{SessionCookieService.CookieName}={TestToken}";

        Assert.Null(
            Invoke("Read", context.Request));
    }

    [Fact]
    public void Read_MissingCookieReturnsNull()
    {
        var context = CreateContext();

        Assert.Null(
            Invoke("Read", context.Request));
    }

    [Fact]
    public void Delete_PreservesSecurityAttributes()
    {
        var context = CreateContext();

        Invoke("Delete", context.Response);

        var cookie = GetCookie(context)
            .ToLowerInvariant();

        Assert.Contains("expires=", cookie);
        Assert.Contains("httponly", cookie);
        Assert.Contains("; secure", cookie);
        Assert.Contains("samesite=lax", cookie);
        Assert.Contains("path=/", cookie);
        Assert.DoesNotContain("domain=", cookie);
    }

    [Fact]
    public void Delete_RejectsInsecureHttp()
    {
        var context = CreateContext(false);

        var exception =
            Assert.Throws<TargetInvocationException>(
                () => Invoke("Delete", context.Response));

        Assert.IsType<InvalidOperationException>(
            exception.InnerException);

        Assert.Equal(0, context.Response.Headers["Set-Cookie"].Count);
    }

    [Fact]
    public void Write_RejectsExpiredSession()
    {
        var context = CreateContext();

        var exception =
            Assert.Throws<TargetInvocationException>(
                () => Invoke(
                    "Write",
                    context.Response,
                    TestToken,
                    true,
                    DateTimeOffset.UtcNow.AddHours(-1)));

        Assert.IsType<ArgumentException>(
            exception.InnerException);

        Assert.Equal(0, context.Response.Headers["Set-Cookie"].Count);
    }
}
