using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using StockGuard.Api.Services.Auth;
using Xunit;

namespace StockGuard.Tests.Http;

public sealed class AntiforgeryConfigurationTests
    : IClassFixture<StockGuardApiFactory>
{
    private readonly StockGuardApiFactory _factory;

    public AntiforgeryConfigurationTests(
        StockGuardApiFactory factory)
    {
        _factory = factory;
    }

    private AntiforgeryOptions GetOptions()
    {
        using var scope =
            _factory.Services.CreateScope();

        return scope.ServiceProvider
            .GetRequiredService<IOptions<AntiforgeryOptions>>()
            .Value;
    }

    [Fact]
    public void FrameworkAntiforgery_IsRegistered()
    {
        using var scope =
            _factory.Services.CreateScope();

        Assert.NotNull(
            scope.ServiceProvider
                .GetRequiredService<IAntiforgery>());
    }

    [Fact]
    public void TokenService_IsRegistered()
    {
        using var scope =
            _factory.Services.CreateScope();

        Assert.NotNull(
            scope.ServiceProvider
                .GetRequiredService<AntiforgeryTokenService>());
    }

    [Fact]
    public void ValidationService_IsRegistered()
    {
        using var scope =
            _factory.Services.CreateScope();

        Assert.NotNull(
            scope.ServiceProvider
                .GetRequiredService<AntiforgeryValidationService>());
    }

    [Fact]
    public void TokenService_HasScopedLifetime()
    {
        using var first =
            _factory.Services.CreateScope();

        using var second =
            _factory.Services.CreateScope();

        var firstService = first.ServiceProvider
            .GetRequiredService<AntiforgeryTokenService>();

        Assert.Same(
            firstService,
            first.ServiceProvider
                .GetRequiredService<AntiforgeryTokenService>());

        Assert.NotSame(
            firstService,
            second.ServiceProvider
                .GetRequiredService<AntiforgeryTokenService>());
    }

    [Fact]
    public void ValidationService_HasScopedLifetime()
    {
        using var first =
            _factory.Services.CreateScope();

        using var second =
            _factory.Services.CreateScope();

        var firstService = first.ServiceProvider
            .GetRequiredService<AntiforgeryValidationService>();

        Assert.Same(
            firstService,
            first.ServiceProvider
                .GetRequiredService<AntiforgeryValidationService>());

        Assert.NotSame(
            firstService,
            second.ServiceProvider
                .GetRequiredService<AntiforgeryValidationService>());
    }

    [Fact]
    public void HeaderName_IsAngularCompatible()
    {
        Assert.Equal(
            "X-XSRF-TOKEN",
            GetOptions().HeaderName);

        Assert.Equal(
            AntiforgeryTokenService.RequestHeaderName,
            GetOptions().HeaderName);

        Assert.Equal(
            "XSRF-TOKEN",
            AntiforgeryTokenService.RequestCookieName);
    }

    [Fact]
    public void CookieName_UsesHostPrefix()
    {
        Assert.Equal(
            "__Host-StockGuard.Antiforgery",
            GetOptions().Cookie.Name);
    }

    [Fact]
    public void Cookie_IsHttpOnly()
    {
        Assert.True(GetOptions().Cookie.HttpOnly);
    }

    [Fact]
    public void Cookie_AlwaysRequiresHttps()
    {
        Assert.Equal(
            CookieSecurePolicy.Always,
            GetOptions().Cookie.SecurePolicy);
    }

    [Fact]
    public void Cookie_UsesStrictSameSite()
    {
        Assert.Equal(
            SameSiteMode.Strict,
            GetOptions().Cookie.SameSite);
    }

    [Fact]
    public void Cookie_UsesRootPath()
    {
        Assert.Equal("/", GetOptions().Cookie.Path);
    }

    [Fact]
    public void Cookie_DoesNotSpecifyDomain()
    {
        Assert.Null(GetOptions().Cookie.Domain);
    }

    [Fact]
    public void Cookie_IsEssential()
    {
        Assert.True(GetOptions().Cookie.IsEssential);
    }

    [Fact]
    public void AuthenticationAndAntiforgeryCookies_AreDistinct()
    {
        Assert.NotEqual(
            SessionCookieService.CookieName,
            GetOptions().Cookie.Name);

        Assert.NotEqual(
            AntiforgeryTokenService.RequestCookieName,
            GetOptions().Cookie.Name);

        Assert.NotEqual(
            SessionCookieService.CookieName,
            AntiforgeryTokenService.RequestCookieName);
    }
}
