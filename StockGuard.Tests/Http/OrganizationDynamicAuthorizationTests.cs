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

public sealed class OrganizationDynamicAuthorizationTests
    : IClassFixture<StockGuardApiFactory>
{
    private readonly StockGuardApiFactory _factory;

    public OrganizationDynamicAuthorizationTests(
        StockGuardApiFactory factory)
    {
        _factory = factory;
    }

    private async Task<bool> AuthorizeAsync(
        string token,
        Guid organizationId,
        OrganizationPermission permission,
        CancellationToken cancellationToken = default)
    {
        using var scope =
            _factory.Services.CreateScope();

        var context = new DefaultHttpContext
        {
            RequestServices = scope.ServiceProvider,
            RequestAborted = cancellationToken
        };

        context.Request.Scheme = "https";

        context.Request.Headers["Cookie"] =
            $"{SessionCookieService.CookieName}={token}";

        context.Request.RouteValues["organizationId"] =
            organizationId.ToString("D");

        var authentication =
            await context.AuthenticateAsync(
                SessionAuthenticationHandler.SchemeName);

        var principal = authentication.Succeeded
            ? authentication.Principal!
            : new ClaimsPrincipal(new ClaimsIdentity());

        context.User = principal;

        var authorization = scope.ServiceProvider
            .GetRequiredService<IAuthorizationService>();

        var result = await authorization.AuthorizeAsync(
            principal,
            context,
            OrganizationAuthorizationPolicies
                .GetPolicyName(permission));

        return result.Succeeded;
    }

    [Theory]
    [InlineData("downgrade")]
    [InlineData("promotion")]
    [InlineData("revocation")]
    [InlineData("reactivation")]
    [InlineData("cross-tenant")]
    [InlineData("independent-roles")]
    [InlineData("cancelled")]
    public async Task Authorization_EnforcesMembershipChanges(
        string scenario)
    {
        _factory.VerifyDatabaseIsolation();

        await using var db =
            TestDatabase.CreateContext();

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
            FirstName = "Dynamic",
            LastName = "Authorization",
            IsActive = true,
            EmailConfirmed = true,
            SecurityStamp = Guid.NewGuid().ToString("N")
        };

        var firstOrganization = new Organization
        {
            Id = Guid.NewGuid(),
            Name = $"First {Guid.NewGuid():N}",
            IsActive = true
        };

        var secondOrganization = new Organization
        {
            Id = Guid.NewGuid(),
            Name = $"Second {Guid.NewGuid():N}",
            IsActive = true
        };

        var membership = new OrganizationMembership
        {
            UserId = user.Id,
            OrganizationId = firstOrganization.Id,
            Role = scenario == "promotion"
                ? OrganizationRole.Viewer
                : OrganizationRole.Owner,
            IsActive = scenario != "reactivation"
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
            SecurityStamp = user.SecurityStamp!,
            CreatedAtUtc = now.AddHours(-2),
            LastSeenAtUtc = now.AddHours(-1),
            IdleExpiresAtUtc = now.AddMinutes(30),
            AbsoluteExpiresAtUtc = now.AddHours(10),
            RememberMe = false
        };

        db.Users.Add(user);

        db.Organizations.AddRange(
            firstOrganization,
            secondOrganization);

        db.OrganizationMemberships.Add(membership);

        db.UserSessions.Add(session);

        try
        {
            await db.SaveChangesAsync();

            var firstId = firstOrganization.Id;
            var secondId = secondOrganization.Id;

            switch (scenario)
            {
                case "downgrade":

                    Assert.True(await AuthorizeAsync(
                        token,
                        firstId,
                        OrganizationPermission.DeleteOrganization));

                    membership.Role =
                        OrganizationRole.Viewer;

                    await db.SaveChangesAsync();

                    Assert.False(await AuthorizeAsync(
                        token,
                        firstId,
                        OrganizationPermission.DeleteOrganization));

                    Assert.True(await AuthorizeAsync(
                        token,
                        firstId,
                        OrganizationPermission.ViewDashboard));

                    break;

                case "promotion":

                    Assert.False(await AuthorizeAsync(
                        token,
                        firstId,
                        OrganizationPermission.ManageIntegrations));

                    membership.Role =
                        OrganizationRole.Admin;

                    await db.SaveChangesAsync();

                    Assert.True(await AuthorizeAsync(
                        token,
                        firstId,
                        OrganizationPermission.ManageIntegrations));

                    Assert.False(await AuthorizeAsync(
                        token,
                        firstId,
                        OrganizationPermission.DeleteOrganization));

                    break;

                case "revocation":

                    Assert.True(await AuthorizeAsync(
                        token,
                        firstId,
                        OrganizationPermission.ViewDashboard));

                    membership.IsActive = false;

                    await db.SaveChangesAsync();

                    Assert.False(await AuthorizeAsync(
                        token,
                        firstId,
                        OrganizationPermission.ViewDashboard));

                    break;

                case "reactivation":

                    Assert.False(await AuthorizeAsync(
                        token,
                        firstId,
                        OrganizationPermission.ViewDashboard));

                    membership.IsActive = true;

                    await db.SaveChangesAsync();

                    Assert.True(await AuthorizeAsync(
                        token,
                        firstId,
                        OrganizationPermission.ViewDashboard));

                    break;

                case "cross-tenant":

                    Assert.True(await AuthorizeAsync(
                        token,
                        firstId,
                        OrganizationPermission.ViewDashboard));

                    foreach (var permission in
                        Enum.GetValues<OrganizationPermission>())
                    {
                        Assert.False(await AuthorizeAsync(
                            token,
                            secondId,
                            permission));
                    }

                    break;

                case "independent-roles":

                    db.OrganizationMemberships.Add(
                        new OrganizationMembership
                        {
                            UserId = user.Id,
                            OrganizationId = secondId,
                            Role = OrganizationRole.Viewer,
                            IsActive = true
                        });

                    await db.SaveChangesAsync();

                    Assert.True(await AuthorizeAsync(
                        token,
                        firstId,
                        OrganizationPermission.DeleteOrganization));

                    Assert.True(await AuthorizeAsync(
                        token,
                        secondId,
                        OrganizationPermission.ViewDashboard));

                    Assert.False(await AuthorizeAsync(
                        token,
                        secondId,
                        OrganizationPermission.DeleteOrganization));

                    Assert.False(await AuthorizeAsync(
                        token,
                        secondId,
                        OrganizationPermission.ManageIntegrations));

                    break;

                case "cancelled":

                    using (var cancellation =
                        new CancellationTokenSource())
                    {
                        cancellation.Cancel();

                        await Assert.ThrowsAnyAsync<
                            OperationCanceledException>(
                            async () =>
                            {
                                await AuthorizeAsync(
                                    token,
                                    firstId,
                                    OrganizationPermission.ViewDashboard,
                                    cancellation.Token);
                            });
                    }

                    break;

                default:
                    throw new InvalidOperationException(
                        "Unknown test scenario.");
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
                    (x.OrganizationId == firstOrganization.Id ||
                     x.OrganizationId == secondOrganization.Id))
                .ExecuteDeleteAsync();

            await cleanup.Users
                .Where(x => x.Id == user.Id)
                .ExecuteDeleteAsync();

            await cleanup.Organizations
                .Where(x =>
                    x.Id == firstOrganization.Id ||
                    x.Id == secondOrganization.Id)
                .ExecuteDeleteAsync();

            await transaction.CommitAsync();
        }
    }
}
