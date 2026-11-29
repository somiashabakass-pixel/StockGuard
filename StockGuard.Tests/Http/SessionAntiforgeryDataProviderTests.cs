using System.Security.Claims;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using StockGuard.Api.Services.Auth;
using Xunit;

namespace StockGuard.Tests.Http;

public sealed class SessionAntiforgeryDataProviderTests
    : IClassFixture<StockGuardApiFactory>
{
    private readonly StockGuardApiFactory _factory;

    private readonly SessionAntiforgeryDataProvider _provider =
        new();

    public SessionAntiforgeryDataProviderTests(
        StockGuardApiFactory factory)
    {
        _factory = factory;
    }

    private static DefaultHttpContext CreateContext(
        bool authenticated,
        params string[] sessionIds)
    {
        var context = new DefaultHttpContext();

        context.Request.Scheme = "https";

        var claims = new List<Claim>
        {
            new Claim(
                ClaimTypes.NameIdentifier,
                Guid.NewGuid().ToString("D"))
        };

        foreach (var sessionId in sessionIds)
        {
            claims.Add(
                new Claim(
                    SessionAuthenticationHandler.SessionIdClaim,
                    sessionId));
        }

        context.User = new ClaimsPrincipal(
            new ClaimsIdentity(
                claims,
                authenticated
                    ? SessionAuthenticationHandler.SchemeName
                    : null));

        return context;
    }

    [Fact]
    public void Provider_IsRegistered()
    {
        using var scope =
            _factory.Services.CreateScope();

        var provider = scope.ServiceProvider
            .GetRequiredService<IAntiforgeryAdditionalDataProvider>();

        Assert.IsType<SessionAntiforgeryDataProvider>(
            provider);
    }

    [Fact]
    public void AnonymousIdentity_GeneratesAnonymousData()
    {
        var context = CreateContext(false);

        Assert.Equal(
            "anonymous:v1",
            _provider.GetAdditionalData(context));
    }

    [Fact]
    public void AnonymousIdentity_AcceptsAnonymousData()
    {
        var context = CreateContext(false);

        Assert.True(
            _provider.ValidateAdditionalData(
                context,
                "anonymous:v1"));
    }

    [Fact]
    public void AnonymousIdentity_RejectsSessionData()
    {
        var context = CreateContext(false);

        Assert.False(
            _provider.ValidateAdditionalData(
                context,
                $"session:v1:{Guid.NewGuid():D}"));
    }

    [Fact]
    public void ValidSession_GeneratesCanonicalData()
    {
        var sessionId = Guid.NewGuid();

        var context = CreateContext(
            true,
            sessionId.ToString("D"));

        Assert.Equal(
            $"session:v1:{sessionId:D}",
            _provider.GetAdditionalData(context));
    }

    [Fact]
    public void MatchingSessionData_IsAccepted()
    {
        var sessionId = Guid.NewGuid();

        var context = CreateContext(
            true,
            sessionId.ToString("D"));

        Assert.True(
            _provider.ValidateAdditionalData(
                context,
                $"session:v1:{sessionId:D}"));
    }

    [Fact]
    public void DifferentSessionData_IsRejected()
    {
        var context = CreateContext(
            true,
            Guid.NewGuid().ToString("D"));

        Assert.False(
            _provider.ValidateAdditionalData(
                context,
                $"session:v1:{Guid.NewGuid():D}"));
    }

    [Fact]
    public void MissingSessionClaim_FailsClosed()
    {
        var context = CreateContext(true);

        Assert.Throws<InvalidOperationException>(
            () => _provider.GetAdditionalData(context));

        Assert.False(
            _provider.ValidateAdditionalData(
                context,
                "anonymous:v1"));
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("invalid-session")]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    [InlineData("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    public void InvalidSessionClaim_FailsClosed(
        string sessionId)
    {
        var context = CreateContext(true, sessionId);

        Assert.Throws<InvalidOperationException>(
            () => _provider.GetAdditionalData(context));

        Assert.False(
            _provider.ValidateAdditionalData(
                context,
                $"session:v1:{sessionId}"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DuplicateSessionClaims_FailClosed(
        bool identical)
    {
        var first = Guid.NewGuid().ToString("D");

        var second = identical
            ? first
            : Guid.NewGuid().ToString("D");

        var context = CreateContext(
            true,
            first,
            second);

        Assert.Throws<InvalidOperationException>(
            () => _provider.GetAdditionalData(context));

        Assert.False(
            _provider.ValidateAdditionalData(
                context,
                $"session:v1:{first}"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("anonymous:v1")]
    [InlineData("session:v2")]
    [InlineData("invalid-data")]
    public void UnexpectedAdditionalData_IsRejected(
        string additionalData)
    {
        var context = CreateContext(
            true,
            Guid.NewGuid().ToString("D"));

        Assert.False(
            _provider.ValidateAdditionalData(
                context,
                additionalData));
    }

    [Fact]
    public void UnauthenticatedSessionClaim_IsNotTrusted()
    {
        var sessionId = Guid.NewGuid();

        var context = CreateContext(
            false,
            sessionId.ToString("D"));

        Assert.Equal(
            "anonymous:v1",
            _provider.GetAdditionalData(context));

        Assert.False(
            _provider.ValidateAdditionalData(
                context,
                $"session:v1:{sessionId:D}"));
    }

    [Fact]
    public void NullContext_IsRejected()
    {
        Assert.Throws<ArgumentNullException>(
            () => _provider.GetAdditionalData(null!));

        Assert.Throws<ArgumentNullException>(
            () => _provider.ValidateAdditionalData(
                null!,
                "anonymous:v1"));
    }
}
