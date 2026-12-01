using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using StockGuard.Api.Services.Auth;
using StockGuard.Infrastructure.Data.Entities;
using StockGuard.Tests.Integration;
using Xunit;

namespace StockGuard.Tests.Http;

public sealed class OrganizationSwitchingHttpTests
    : IClassFixture<StockGuardApiFactory>
{
    private readonly StockGuardApiFactory _factory;

    public OrganizationSwitchingHttpTests(
        StockGuardApiFactory factory)
    {
        _factory = factory;
    }

    [Theory]
    [InlineData("owner")]
    [InlineData("viewer")]
    [InlineData("sequential-switching")]
    [InlineData("concurrent-switching")]
    [InlineData("unrelated-organization")]
    [InlineData("unknown-organization")]
    [InlineData("empty-organization")]
    [InlineData("malformed-organization")]
    [InlineData("missing-cookie")]
    [InlineData("invalid-token")]
    [InlineData("expired-session")]
    [InlineData("revoked-session")]
    [InlineData("membership-revoked")]
    [InlineData("role-changed")]
    [InlineData("organization-deactivated")]
    [InlineData("forged-headers")]
    [InlineData("cross-site")]
    [InlineData("same-site")]
    [InlineData("same-origin")]
    public async Task Switching_EnforcesTenantIsolation(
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
            FirstName = "Switching",
            LastName = "Security",
            IsActive = true,
            EmailConfirmed = true,
            SecurityStamp = Guid.NewGuid().ToString("N")
        };

        var first = new Organization
        {
            Id = Guid.NewGuid(),
            Name = $"First {Guid.NewGuid():N}",
            IsActive = true
        };

        var second = new Organization
        {
            Id = Guid.NewGuid(),
            Name = $"Second {Guid.NewGuid():N}",
            IsActive = true
        };

        var unrelated = new Organization
        {
            Id = Guid.NewGuid(),
            Name = $"Unrelated {Guid.NewGuid():N}",
            IsActive = true
        };

        var firstMembership = new OrganizationMembership
        {
            UserId = user.Id,
            OrganizationId = first.Id,
            Role = OrganizationRole.Owner,
            IsActive = true
        };

        var secondMembership = new OrganizationMembership
        {
            UserId = user.Id,
            OrganizationId = second.Id,
            Role = OrganizationRole.Viewer,
            IsActive = true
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

        if (scenario == "expired-session")
            session.IdleExpiresAtUtc = now.AddMinutes(-10);

        if (scenario == "revoked-session")
            session.RevokedAtUtc = now.AddMinutes(-1);

        db.Users.Add(user);

        db.Organizations.AddRange(
            first, second, unrelated);

        db.OrganizationMemberships.AddRange(
            firstMembership, secondMembership);

        db.UserSessions.Add(session);

        try
        {
            await db.SaveChangesAsync();

            using var client = _factory.CreateClient(
                new WebApplicationFactoryClientOptions
                {
                    BaseAddress = new Uri("https://localhost"),
                    AllowAutoRedirect = false,
                    HandleCookies = false
                });

            async Task CheckAsync(
                string organizationId,
                HttpStatusCode expected,
                string? expectedRole = null)
            {
                using var request = new HttpRequestMessage(
                    HttpMethod.Get,
                    $"/api/organizations/{organizationId}");

                if (scenario != "missing-cookie")
                {
                    var suppliedToken =
                        scenario == "invalid-token"
                            ? "invalid"
                            : token;

                    request.Headers.TryAddWithoutValidation(
                        "Cookie",
                        $"{SessionCookieService.CookieName}={suppliedToken}");
                }

                if (scenario == "cross-site" ||
                    scenario == "same-site" ||
                    scenario == "same-origin")
                {
                    request.Headers.TryAddWithoutValidation(
                        "Sec-Fetch-Site", scenario);
                }

                if (scenario == "forged-headers")
                {
                    request.Headers.TryAddWithoutValidation(
                        "X-Organization-Id",
                        first.Id.ToString("D"));

                    request.Headers.TryAddWithoutValidation(
                        "X-Role", "Owner");
                }

                using var response =
                    await client.SendAsync(request);

                Assert.Equal(expected, response.StatusCode);

                if (expected != HttpStatusCode.NotFound)
                {
                    Assert.True(
                        response.Headers.CacheControl?.NoStore
                            == true);
                }

                if (expected != HttpStatusCode.OK)
                    return;

                using var json = JsonDocument.Parse(
                    await response.Content.ReadAsStringAsync());

                Assert.Equal(
                    Guid.Parse(organizationId),
                    json.RootElement
                        .GetProperty("organizationId")
                        .GetGuid());

                Assert.Equal(
                    expectedRole,
                    json.RootElement
                        .GetProperty("role")
                        .GetString());

                Assert.Equal(
                    2,
                    json.RootElement.EnumerateObject().Count());
            }

            var firstId = first.Id.ToString("D");
            var secondId = second.Id.ToString("D");

            switch (scenario)
            {
                case "owner":
                case "same-origin":
                    await CheckAsync(
                        firstId, HttpStatusCode.OK, "Owner");
                    break;

                case "viewer":
                case "forged-headers":
                    await CheckAsync(
                        secondId, HttpStatusCode.OK, "Viewer");
                    break;

                case "sequential-switching":
                    await CheckAsync(
                        firstId, HttpStatusCode.OK, "Owner");

                    await CheckAsync(
                        secondId, HttpStatusCode.OK, "Viewer");

                    await CheckAsync(
                        firstId, HttpStatusCode.OK, "Owner");
                    break;

                case "concurrent-switching":
                    await Task.WhenAll(
                        CheckAsync(
                            firstId, HttpStatusCode.OK, "Owner"),
                        CheckAsync(
                            secondId, HttpStatusCode.OK, "Viewer"));
                    break;

                case "unrelated-organization":
                    await CheckAsync(
                        unrelated.Id.ToString("D"),
                        HttpStatusCode.Forbidden);
                    break;

                case "unknown-organization":
                    await CheckAsync(
                        Guid.NewGuid().ToString("D"),
                        HttpStatusCode.Forbidden);
                    break;

                case "empty-organization":
                    await CheckAsync(
                        Guid.Empty.ToString("D"),
                        HttpStatusCode.Forbidden);
                    break;

                case "malformed-organization":
                    await CheckAsync(
                        "invalid",
                        HttpStatusCode.NotFound);
                    break;

                case "missing-cookie":
                case "invalid-token":
                case "expired-session":
                case "revoked-session":
                    await CheckAsync(
                        firstId, HttpStatusCode.Unauthorized);
                    break;

                case "cross-site":
                case "same-site":
                    await CheckAsync(
                        firstId, HttpStatusCode.Forbidden);
                    break;

                case "membership-revoked":
                    await CheckAsync(
                        firstId, HttpStatusCode.OK, "Owner");

                    firstMembership.IsActive = false;
                    await db.SaveChangesAsync();

                    await CheckAsync(
                        firstId, HttpStatusCode.Forbidden);

                    await CheckAsync(
                        secondId, HttpStatusCode.OK, "Viewer");
                    break;

                case "role-changed":
                    await CheckAsync(
                        firstId, HttpStatusCode.OK, "Owner");

                    firstMembership.Role = OrganizationRole.Analyst;
                    await db.SaveChangesAsync();

                    await CheckAsync(
                        firstId, HttpStatusCode.OK, "Analyst");

                    await CheckAsync(
                        secondId, HttpStatusCode.OK, "Viewer");
                    break;

                case "organization-deactivated":
                    await CheckAsync(
                        firstId, HttpStatusCode.OK, "Owner");

                    first.IsActive = false;
                    await db.SaveChangesAsync();

                    await CheckAsync(
                        firstId, HttpStatusCode.Forbidden);

                    await CheckAsync(
                        secondId, HttpStatusCode.OK, "Viewer");
                    break;

                default:
                    throw new InvalidOperationException(
                        $"Unknown scenario: {scenario}");
            }
        }
        finally
        {
            await using var cleanup =
                TestDatabase.CreateContext();

            await using var transaction =
                await cleanup.Database.BeginTransactionAsync();

            await cleanup.UserSessions
                .Where(x => x.Id == session.Id &&
                            x.UserId == user.Id)
                .ExecuteDeleteAsync();

            await cleanup.OrganizationMemberships
                .Where(x => x.UserId == user.Id &&
                    (x.OrganizationId == first.Id ||
                     x.OrganizationId == second.Id))
                .ExecuteDeleteAsync();

            await cleanup.Users
                .Where(x => x.Id == user.Id)
                .ExecuteDeleteAsync();

            await cleanup.Organizations
                .Where(x => x.Id == first.Id ||
                            x.Id == second.Id ||
                            x.Id == unrelated.Id)
                .ExecuteDeleteAsync();

            await transaction.CommitAsync();
        }
    }
}
