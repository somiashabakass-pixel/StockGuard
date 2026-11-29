using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using StockGuard.Api.Services.Auth;
using Xunit;

namespace StockGuard.Tests.Http;

public sealed class AntiforgeryIdentityBoundaryTests
{
    private readonly SessionAntiforgeryDataProvider _provider =
        new();

    private static ClaimsIdentity CreateIdentity(
        string? scheme,
        Guid? sessionId)
    {
        var claims = new List<Claim>
        {
            new Claim(
                ClaimTypes.NameIdentifier,
                Guid.NewGuid().ToString("D"))
        };

        if (sessionId.HasValue)
        {
            claims.Add(
                new Claim(
                    SessionAuthenticationHandler.SessionIdClaim,
                    sessionId.Value.ToString("D")));
        }

        return new ClaimsIdentity(claims, scheme);
    }

    private static DefaultHttpContext CreateContext(
        params ClaimsIdentity[] identities)
    {
        var context = new DefaultHttpContext();

        context.Request.Scheme = "https";

        context.User = new ClaimsPrincipal(identities);

        return context;
    }

    private void AssertRejected(
        HttpContext context,
        string additionalData)
    {
        Assert.Throws<InvalidOperationException>(
            () => _provider.GetAdditionalData(context));

        Assert.False(
            _provider.ValidateAdditionalData(
                context,
                additionalData));

        Assert.False(
            _provider.ValidateAdditionalData(
                context,
                "anonymous:v1"));
    }

    [Fact]
    public void UnsupportedAuthenticationScheme_IsRejected()
    {
        var sessionId = Guid.NewGuid();

        var context = CreateContext(
            CreateIdentity("UnsupportedScheme", sessionId));

        AssertRejected(
            context,
            $"session:v1:{sessionId:D}");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void MultipleAuthenticatedIdentities_AreRejected(
        bool sameSession)
    {
        var first = Guid.NewGuid();

        var second = sameSession
            ? first
            : Guid.NewGuid();

        var context = CreateContext(
            CreateIdentity(
                SessionAuthenticationHandler.SchemeName,
                first),
            CreateIdentity(
                SessionAuthenticationHandler.SchemeName,
                second));

        AssertRejected(
            context,
            $"session:v1:{first:D}");
    }

    [Fact]
    public void MixedAuthenticationSchemes_AreRejected()
    {
        var sessionId = Guid.NewGuid();

        var context = CreateContext(
            CreateIdentity(
                SessionAuthenticationHandler.SchemeName,
                sessionId),
            CreateIdentity(
                "ExternalScheme",
                Guid.NewGuid()));

        AssertRejected(
            context,
            $"session:v1:{sessionId:D}");
    }

    [Fact]
    public void UnauthenticatedIdentity_CannotSupplyMissingClaim()
    {
        var sessionId = Guid.NewGuid();

        var context = CreateContext(
            CreateIdentity(
                SessionAuthenticationHandler.SchemeName,
                null),
            CreateIdentity(null, sessionId));

        AssertRejected(
            context,
            $"session:v1:{sessionId:D}");
    }

    [Fact]
    public void UnauthenticatedFirstIdentity_CannotDowngradeSession()
    {
        var sessionId = Guid.NewGuid();

        var context = CreateContext(
            CreateIdentity(null, null),
            CreateIdentity(
                SessionAuthenticationHandler.SchemeName,
                sessionId));

        Assert.Equal(
            $"session:v1:{sessionId:D}",
            _provider.GetAdditionalData(context));

        Assert.False(
            _provider.ValidateAdditionalData(
                context,
                "anonymous:v1"));
    }

    [Fact]
    public void UnauthenticatedClaim_CannotOverrideValidSession()
    {
        var validSession = Guid.NewGuid();

        var untrustedSession = Guid.NewGuid();

        var context = CreateContext(
            CreateIdentity(
                SessionAuthenticationHandler.SchemeName,
                validSession),
            CreateIdentity(null, untrustedSession));

        Assert.Equal(
            $"session:v1:{validSession:D}",
            _provider.GetAdditionalData(context));

        Assert.True(
            _provider.ValidateAdditionalData(
                context,
                $"session:v1:{validSession:D}"));

        Assert.False(
            _provider.ValidateAdditionalData(
                context,
                $"session:v1:{untrustedSession:D}"));
    }

    [Fact]
    public void MultipleAnonymousIdentities_RemainAnonymous()
    {
        var context = CreateContext(
            CreateIdentity(null, Guid.NewGuid()),
            CreateIdentity(null, Guid.NewGuid()));

        Assert.Equal(
            "anonymous:v1",
            _provider.GetAdditionalData(context));

        Assert.True(
            _provider.ValidateAdditionalData(
                context,
                "anonymous:v1"));
    }
}
