using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using StockGuard.Api.Services.Auth;
using StockGuard.Api.Services.Authorization;
using StockGuard.Infrastructure.Data.Entities;
using StockGuard.Tests.Integration;
using Xunit;

namespace StockGuard.Tests.Http;

public sealed class OrganizationContextAuthenticationTests
    : IClassFixture<StockGuardApiFactory>
{
    private readonly StockGuardApiFactory _factory;

    public OrganizationContextAuthenticationTests(
        StockGuardApiFactory factory)
    {
        _factory = factory;
    }

    [Theory]
    [InlineData("valid")]
    [InlineData("missing-cookie")]
    [InlineData("malformed-token")]
    [InlineData("unknown-token")]
    [InlineData("expired-idle")]
    [InlineData("expired-absolute")]
    [InlineData("revoked-session")]
    [InlineData("forged-principal")]
    [InlineData("duplicate-cookie")]
    [InlineData("stamp-mismatch")]
    [InlineData("wrong-organization")]
    [InlineData("insecure-http")]
    [InlineData("inactive-membership")]
    [InlineData("inactive-user")]
    [InlineData("unconfirmed-user")]
    [InlineData("inactive-organization")]
    [InlineData("fake-owner-role")]
    [InlineData("empty-organization")]
    public async Task Resolver_EnforcesAuthentication(
        string scenario)
    {
        _factory.VerifyDatabaseIsolation();

        await using var db = TestDatabase.CreateContext();

        Assert.Equal(
            "stockguard_test",
            db.Database.GetDbConnection().Database);

        var email = $"{Guid.NewGuid():N}@example.test";

        var user = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            Email = email,
            UserName = email,
            NormalizedEmail = email.ToUpperInvariant(),
            NormalizedUserName = email.ToUpperInvariant(),
            FirstName = "Authorization",
            LastName = "Test",
            IsActive = scenario != "inactive-user",
            EmailConfirmed = scenario != "unconfirmed-user",
            SecurityStamp = Guid.NewGuid().ToString("N")
        };

        var organization = new Organization
        {
            Id = Guid.NewGuid(),
            Name = $"Resolver Test {Guid.NewGuid():N}",
            IsActive = scenario != "inactive-organization"
        };

        var membership = new OrganizationMembership
        {
            UserId = user.Id,
            OrganizationId = organization.Id,
            Role = OrganizationRole.Viewer,
            IsActive = scenario != "inactive-membership"
        };

        var generator = new SessionTokenGenerator();

        var token = generator.GenerateToken();

        Assert.True(
            generator.TryHashToken(token, out var hash));

        var now = DateTime.UtcNow;

        var session = new UserSession
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            TokenHash = hash,
            SecurityStamp = scenario == "stamp-mismatch"
                ? Guid.NewGuid().ToString("N")
                : user.SecurityStamp!,
            CreatedAtUtc = now.AddHours(-2),
            LastSeenAtUtc = now.AddHours(-1),
            IdleExpiresAtUtc = now.AddMinutes(30),
            AbsoluteExpiresAtUtc = now.AddHours(10),
            RememberMe = false
        };

        if (scenario == "expired-idle")
        {
            session.IdleExpiresAtUtc = now.AddMinutes(-10);
        }

        if (scenario == "expired-absolute")
        {
            session.IdleExpiresAtUtc = now.AddMinutes(-20);
            session.AbsoluteExpiresAtUtc = now.AddMinutes(-10);
        }

        if (scenario == "revoked-session")
        {
            session.RevokedAtUtc = now.AddMinutes(-1);
        }

        db.Users.Add(user);
        db.Organizations.Add(organization);
        db.OrganizationMemberships.Add(membership);
        db.UserSessions.Add(session);

        try
        {
            await db.SaveChangesAsync();

            using var scope =
                _factory.Services.CreateScope();

            var resolver = scope.ServiceProvider
                .GetRequiredService<OrganizationContextResolver>();

            var context = new DefaultHttpContext
            {
                RequestServices = scope.ServiceProvider
            };

            context.Request.Scheme =
                scenario == "insecure-http"
                    ? "http"
                    : "https";

            var cookieName =
                SessionCookieService.CookieName;

            context.Request.Headers["Cookie"] =
                $"{cookieName}={token}";

            var requestedOrganization = organization.Id;

            switch (scenario)
            {
                case "missing-cookie":
                    context.Request.Headers.Remove("Cookie");
                    break;

                case "malformed-token":
                    context.Request.Headers["Cookie"] =
                        $"{cookieName}=invalid";
                    break;

                case "unknown-token":
                    context.Request.Headers["Cookie"] =
                        $"{cookieName}={generator.GenerateToken()}";
                    break;

                case "duplicate-cookie":
                    context.Request.Headers["Cookie"] =
                        $"{cookieName}={token}; {cookieName}={token}";
                    break;

                case "wrong-organization":
                    requestedOrganization = Guid.NewGuid();
                    break;

                case "empty-organization":
                    requestedOrganization = Guid.Empty;
                    break;

                case "forged-principal":
                case "fake-owner-role":
                    context.User = new ClaimsPrincipal(
                        new ClaimsIdentity(
                            new[]
                            {
                                new Claim(
                                    ClaimTypes.NameIdentifier,
                                    user.Id.ToString("D")),

                                new Claim(
                                    SessionAuthenticationHandler.SessionIdClaim,
                                    session.Id.ToString("D")),

                                new Claim(
                                    ClaimTypes.Role,
                                    "Owner")
                            },
                            SessionAuthenticationHandler.SchemeName));

                    if (scenario == "forged-principal")
                    {
                        context.Request.Headers.Remove("Cookie");
                    }

                    break;
            }

            var result = await resolver.ResolveAsync(
                context,
                requestedOrganization);

            if (scenario == "valid" ||
                scenario == "fake-owner-role")
            {
                Assert.NotNull(result);
                Assert.Equal(user.Id, result.UserId);
                Assert.Equal(organization.Id, result.OrganizationId);
                Assert.Equal(OrganizationRole.Viewer, result.Role);
            }
            else
            {
                Assert.Null(result);
            }
        }
        finally
        {
            await using var cleanup =
                TestDatabase.CreateContext();

            await using var transaction =
                await cleanup.Database.BeginTransactionAsync();

            await cleanup.UserSessions
                .Where(x =>
                    x.Id == session.Id &&
                    x.UserId == user.Id)
                .ExecuteDeleteAsync();

            await cleanup.OrganizationMemberships
                .Where(x =>
                    x.UserId == user.Id &&
                    x.OrganizationId == organization.Id)
                .ExecuteDeleteAsync();

            await cleanup.Users
                .Where(x => x.Id == user.Id)
                .ExecuteDeleteAsync();

            await cleanup.Organizations
                .Where(x => x.Id == organization.Id)
                .ExecuteDeleteAsync();

            await transaction.CommitAsync();
        }
    }


    [Theory]
    [InlineData("valid")]
    [InlineData("insufficient-permission")]
    [InlineData("missing-route")]
    [InlineData("malformed-route")]
    [InlineData("missing-cookie")]
    [InlineData("malformed-token")]
    [InlineData("unknown-token")]
    [InlineData("expired-idle")]
    [InlineData("expired-absolute")]
    [InlineData("revoked-session")]
    [InlineData("forged-principal")]
    [InlineData("duplicate-cookie")]
    [InlineData("stamp-mismatch")]
    [InlineData("wrong-organization")]
    [InlineData("insecure-http")]
    [InlineData("inactive-membership")]
    [InlineData("inactive-user")]
    [InlineData("unconfirmed-user")]
    [InlineData("inactive-organization")]
    [InlineData("fake-owner-role")]
    [InlineData("empty-organization")]
    public async Task AuthorizationPolicy_EnforcesAuthentication(
        string scenario)
    {
        _factory.VerifyDatabaseIsolation();

        await using var db = TestDatabase.CreateContext();

        Assert.Equal(
            "stockguard_test",
            db.Database.GetDbConnection().Database);

        var email = $"{Guid.NewGuid():N}@example.test";

        var user = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            Email = email,
            UserName = email,
            NormalizedEmail = email.ToUpperInvariant(),
            NormalizedUserName = email.ToUpperInvariant(),
            FirstName = "Authorization",
            LastName = "Test",
            IsActive = scenario != "inactive-user",
            EmailConfirmed = scenario != "unconfirmed-user",
            SecurityStamp = Guid.NewGuid().ToString("N")
        };

        var organization = new Organization
        {
            Id = Guid.NewGuid(),
            Name = $"Resolver Test {Guid.NewGuid():N}",
            IsActive = scenario != "inactive-organization"
        };

        var membership = new OrganizationMembership
        {
            UserId = user.Id,
            OrganizationId = organization.Id,
            Role = OrganizationRole.Viewer,
            IsActive = scenario != "inactive-membership"
        };

        var generator = new SessionTokenGenerator();

        var token = generator.GenerateToken();

        Assert.True(
            generator.TryHashToken(token, out var hash));

        var now = DateTime.UtcNow;

        var session = new UserSession
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            TokenHash = hash,
            SecurityStamp = scenario == "stamp-mismatch"
                ? Guid.NewGuid().ToString("N")
                : user.SecurityStamp!,
            CreatedAtUtc = now.AddHours(-2),
            LastSeenAtUtc = now.AddHours(-1),
            IdleExpiresAtUtc = now.AddMinutes(30),
            AbsoluteExpiresAtUtc = now.AddHours(10),
            RememberMe = false
        };

        if (scenario == "expired-idle")
        {
            session.IdleExpiresAtUtc = now.AddMinutes(-10);
        }

        if (scenario == "expired-absolute")
        {
            session.IdleExpiresAtUtc = now.AddMinutes(-20);
            session.AbsoluteExpiresAtUtc = now.AddMinutes(-10);
        }

        if (scenario == "revoked-session")
        {
            session.RevokedAtUtc = now.AddMinutes(-1);
        }

        db.Users.Add(user);
        db.Organizations.Add(organization);
        db.OrganizationMemberships.Add(membership);
        db.UserSessions.Add(session);

        try
        {
            await db.SaveChangesAsync();

            using var scope =
                _factory.Services.CreateScope();

            var authorization = scope.ServiceProvider
                .GetRequiredService<IAuthorizationService>();

            var context = new DefaultHttpContext
            {
                RequestServices = scope.ServiceProvider
            };

            context.Request.Scheme =
                scenario == "insecure-http"
                    ? "http"
                    : "https";

            var cookieName =
                SessionCookieService.CookieName;

            context.Request.Headers["Cookie"] =
                $"{cookieName}={token}";

            var requestedOrganization = organization.Id;

            switch (scenario)
            {
                case "missing-cookie":
                    context.Request.Headers.Remove("Cookie");
                    break;

                case "malformed-token":
                    context.Request.Headers["Cookie"] =
                        $"{cookieName}=invalid";
                    break;

                case "unknown-token":
                    context.Request.Headers["Cookie"] =
                        $"{cookieName}={generator.GenerateToken()}";
                    break;

                case "duplicate-cookie":
                    context.Request.Headers["Cookie"] =
                        $"{cookieName}={token}; {cookieName}={token}";
                    break;

                case "wrong-organization":
                    requestedOrganization = Guid.NewGuid();
                    break;

                case "empty-organization":
                    requestedOrganization = Guid.Empty;
                    break;

                case "forged-principal":
                case "fake-owner-role":
                    context.User = new ClaimsPrincipal(
                        new ClaimsIdentity(
                            new[]
                            {
                                new Claim(
                                    ClaimTypes.NameIdentifier,
                                    user.Id.ToString("D")),

                                new Claim(
                                    SessionAuthenticationHandler.SessionIdClaim,
                                    session.Id.ToString("D")),

                                new Claim(
                                    ClaimTypes.Role,
                                    "Owner")
                            },
                            SessionAuthenticationHandler.SchemeName));

                    if (scenario == "forged-principal")
                    {
                        context.Request.Headers.Remove("Cookie");
                    }

                    break;
            }

            context.Request.RouteValues["organizationId"] =
                requestedOrganization.ToString("D");

            if (scenario == "missing-route")
            {
                context.Request.RouteValues.Remove(
                    "organizationId");
            }

            if (scenario == "malformed-route")
            {
                context.Request.RouteValues["organizationId"] =
                    "invalid-organization";
            }

            var permission =
                scenario == "insufficient-permission" ||
                scenario == "fake-owner-role"
                    ? OrganizationPermission.DeleteOrganization
                    : OrganizationPermission.ViewDashboard;

            var policyName =
                OrganizationAuthorizationPolicies
                    .GetPolicyName(permission);

            var authentication = await context.AuthenticateAsync(
                SessionAuthenticationHandler.SchemeName);

            var principal = authentication.Succeeded
                ? authentication.Principal!
                : new ClaimsPrincipal(new ClaimsIdentity());

            if (scenario == "forged-principal" ||
                scenario == "fake-owner-role")
            {
                principal = context.User;
            }

            var result = await authorization.AuthorizeAsync(
                principal,
                context,
                policyName);

            if (scenario == "valid")
            {
                Assert.True(result.Succeeded);
            }
            else
            {
                Assert.False(result.Succeeded);
            }
        }
        finally
        {
            await using var cleanup =
                TestDatabase.CreateContext();

            await using var transaction =
                await cleanup.Database.BeginTransactionAsync();

            await cleanup.UserSessions
                .Where(x =>
                    x.Id == session.Id &&
                    x.UserId == user.Id)
                .ExecuteDeleteAsync();

            await cleanup.OrganizationMemberships
                .Where(x =>
                    x.UserId == user.Id &&
                    x.OrganizationId == organization.Id)
                .ExecuteDeleteAsync();

            await cleanup.Users
                .Where(x => x.Id == user.Id)
                .ExecuteDeleteAsync();

            await cleanup.Organizations
                .Where(x => x.Id == organization.Id)
                .ExecuteDeleteAsync();

            await transaction.CommitAsync();
        }
    }


    [Fact]
    public async Task CancelledRequest_IsRejected()
    {
        _factory.VerifyDatabaseIsolation();

        using var scope =
            _factory.Services.CreateScope();

        var resolver = scope.ServiceProvider
            .GetRequiredService<OrganizationContextResolver>();

        using var cancellation =
            new CancellationTokenSource();

        cancellation.Cancel();

        var context = new DefaultHttpContext
        {
            RequestServices = scope.ServiceProvider,
            RequestAborted = cancellation.Token
        };

        context.Request.Scheme = "https";

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            async () =>
            {
                await resolver.ResolveAsync(
                    context,
                    Guid.NewGuid());
            });
    }

    [Fact]
    public async Task NullHttpContext_IsRejected()
    {
        _factory.VerifyDatabaseIsolation();

        using var scope =
            _factory.Services.CreateScope();

        var resolver = scope.ServiceProvider
            .GetRequiredService<OrganizationContextResolver>();

        await Assert.ThrowsAsync<ArgumentNullException>(
            async () =>
            {
                await resolver.ResolveAsync(
                    (HttpContext)null!,
                    Guid.NewGuid());
            });
    }
}
