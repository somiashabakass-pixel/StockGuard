using Microsoft.EntityFrameworkCore;
using System.Security.Claims;
using StockGuard.Api.Services.Auth;
using StockGuard.Api.Services.Authorization;

namespace StockGuard.Tests.Integration;

public sealed class OrganizationContextResolverBoundaryTests
{
    private static ClaimsIdentity CreateIdentity(
        string? scheme = SessionAuthenticationHandler.SchemeName)
    {
        return new ClaimsIdentity(
            new[]
            {
                new Claim(
                    ClaimTypes.NameIdentifier,
                    Guid.NewGuid().ToString("D")),

                new Claim(
                    SessionAuthenticationHandler.SessionIdClaim,
                    Guid.NewGuid().ToString("D"))
            },
            scheme);
    }

    [Theory]
    [InlineData("anonymous")]
    [InlineData("unauthenticated")]
    [InlineData("wrong-scheme")]
    [InlineData("wrong-scheme-case")]
    [InlineData("multiple-identities")]
    [InlineData("missing-user")]
    [InlineData("duplicate-user")]
    [InlineData("malformed-user")]
    [InlineData("empty-user")]
    [InlineData("noncanonical-user")]
    [InlineData("missing-session")]
    [InlineData("duplicate-session")]
    [InlineData("malformed-session")]
    [InlineData("empty-session")]
    [InlineData("noncanonical-session")]
    [InlineData("empty-organization")]
    public async Task InvalidIdentityBoundary_IsDenied(
        string scenario)
    {
        await using var db = TestDatabase.CreateContext();

        var memberships =
            new OrganizationMembershipService(db);

        var resolver =
            new OrganizationContextResolver(memberships);

        var identity = CreateIdentity();

        var principal = new ClaimsPrincipal(identity);

        var organizationId = Guid.NewGuid();

        switch (scenario)
        {
            case "anonymous":
                principal = new ClaimsPrincipal();
                break;

            case "unauthenticated":
                principal = new ClaimsPrincipal(
                    CreateIdentity(null));
                break;

            case "wrong-scheme":
                principal = new ClaimsPrincipal(
                    CreateIdentity("Bearer"));
                break;

            case "wrong-scheme-case":
                principal = new ClaimsPrincipal(
                    CreateIdentity(
                        SessionAuthenticationHandler
                            .SchemeName.ToLowerInvariant()));
                break;

            case "multiple-identities":
                principal.AddIdentity(CreateIdentity());
                break;

            case "missing-user":
                identity.RemoveClaim(
                    identity.FindFirst(
                        ClaimTypes.NameIdentifier)!);
                break;

            case "duplicate-user":
                identity.AddClaim(new Claim(
                    ClaimTypes.NameIdentifier,
                    Guid.NewGuid().ToString("D")));
                break;

            case "malformed-user":
                ReplaceClaim(
                    identity,
                    ClaimTypes.NameIdentifier,
                    "invalid-user");
                break;

            case "empty-user":
                ReplaceClaim(
                    identity,
                    ClaimTypes.NameIdentifier,
                    Guid.Empty.ToString("D"));
                break;

            case "noncanonical-user":
                ReplaceClaim(
                    identity,
                    ClaimTypes.NameIdentifier,
                    Guid.NewGuid().ToString("N"));
                break;

            case "missing-session":
                identity.RemoveClaim(
                    identity.FindFirst(
                        SessionAuthenticationHandler
                            .SessionIdClaim)!);
                break;

            case "duplicate-session":
                identity.AddClaim(new Claim(
                    SessionAuthenticationHandler.SessionIdClaim,
                    Guid.NewGuid().ToString("D")));
                break;

            case "malformed-session":
                ReplaceClaim(
                    identity,
                    SessionAuthenticationHandler.SessionIdClaim,
                    "invalid-session");
                break;

            case "empty-session":
                ReplaceClaim(
                    identity,
                    SessionAuthenticationHandler.SessionIdClaim,
                    Guid.Empty.ToString("D"));
                break;

            case "noncanonical-session":
                ReplaceClaim(
                    identity,
                    SessionAuthenticationHandler.SessionIdClaim,
                    Guid.NewGuid().ToString("N"));
                break;

            case "empty-organization":
                organizationId = Guid.Empty;
                break;

            default:
                throw new InvalidOperationException(
                    "Unknown test scenario.");
        }

        var result = await resolver.ResolveAsync(
            principal,
            organizationId);

        Assert.Null(result);

        Assert.Empty(db.ChangeTracker.Entries());

        Assert.Equal(
            System.Data.ConnectionState.Closed,
            db.Database.GetDbConnection().State);
    }

    [Fact]
    public async Task NullPrincipal_IsRejected()
    {
        await using var db = TestDatabase.CreateContext();

        var resolver = new OrganizationContextResolver(
            new OrganizationMembershipService(db));

        await Assert.ThrowsAsync<ArgumentNullException>(
            async () =>
            {
                await resolver.ResolveAsync(
                    (ClaimsPrincipal)null!,
                    Guid.NewGuid());
            });
    }

    [Fact]
    public async Task CancelledRequest_IsRejected()
    {
        await using var db = TestDatabase.CreateContext();

        var resolver = new OrganizationContextResolver(
            new OrganizationMembershipService(db));

        using var cancellation =
            new CancellationTokenSource();

        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            async () =>
            {
                await resolver.ResolveAsync(
                    new ClaimsPrincipal(CreateIdentity()),
                    Guid.NewGuid(),
                    cancellation.Token);
            });
    }

    private static void ReplaceClaim(
        ClaimsIdentity identity,
        string type,
        string value)
    {
        identity.RemoveClaim(
            identity.FindFirst(type)!);

        identity.AddClaim(
            new Claim(type, value));
    }
}
