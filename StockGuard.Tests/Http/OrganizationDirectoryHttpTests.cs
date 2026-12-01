using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using StockGuard.Api.Services.Auth;
using StockGuard.Infrastructure.Data.Entities;
using StockGuard.Tests.Integration;
using Xunit;

namespace StockGuard.Tests.Http;

public sealed class OrganizationDirectoryHttpTests
    : IClassFixture<StockGuardApiFactory>
{
    private readonly StockGuardApiFactory _factory;

    public OrganizationDirectoryHttpTests(
        StockGuardApiFactory factory)
    {
        _factory = factory;
    }

    [Theory]
    [InlineData("valid", 200)]
    [InlineData("missing-cookie", 401)]
    [InlineData("invalid-token", 401)]
    [InlineData("unknown-token", 401)]
    [InlineData("duplicate-cookie", 401)]
    [InlineData("expired-idle", 401)]
    [InlineData("expired-absolute", 401)]
    [InlineData("revoked-session", 401)]
    [InlineData("stamp-mismatch", 401)]
    [InlineData("inactive-user", 401)]
    [InlineData("unconfirmed-user", 401)]
    [InlineData("cross-site", 403)]
    [InlineData("same-site", 403)]
    [InlineData("same-origin", 200)]
    [InlineData("inactive-membership", 200)]
    [InlineData("inactive-organization", 200)]
    [InlineData("multiple-organizations", 200)]
    [InlineData("membership-revoked", 200)]
    [InlineData("role-changed", 200)]
    [InlineData("forged-headers", 200)]
    public async Task Directory_EnforcesSecurity(
        string scenario,
        int expectedStatus)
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
            FirstName = "Directory",
            LastName = "Security",
            IsActive = scenario != "inactive-user",
            EmailConfirmed = scenario != "unconfirmed-user",
            SecurityStamp = Guid.NewGuid().ToString("N")
        };

        var organization = new Organization
        {
            Id = Guid.NewGuid(),
            Name = $"A Directory {Guid.NewGuid():N}",
            IsActive = scenario != "inactive-organization"
        };

        var secondOrganization = new Organization
        {
            Id = Guid.NewGuid(),
            Name = $"B Directory {Guid.NewGuid():N}",
            IsActive = true
        };

        var unrelatedOrganization = new Organization
        {
            Id = Guid.NewGuid(),
            Name = $"Unrelated {Guid.NewGuid():N}",
            IsActive = true
        };

        var membership = new OrganizationMembership
        {
            UserId = user.Id,
            OrganizationId = organization.Id,
            Role = OrganizationRole.Owner,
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

        db.Organizations.AddRange(
            organization,
            secondOrganization,
            unrelatedOrganization);

        db.OrganizationMemberships.Add(membership);

        if (scenario == "multiple-organizations")
        {
            db.OrganizationMemberships.Add(
                new OrganizationMembership
                {
                    UserId = user.Id,
                    OrganizationId = secondOrganization.Id,
                    Role = OrganizationRole.Analyst,
                    IsActive = true
                });
        }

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

            var cookieName = SessionCookieService.CookieName;
            var cookie = $"{cookieName}={token}";

            if (scenario == "missing-cookie")
                cookie = "";

            if (scenario == "invalid-token")
                cookie = $"{cookieName}=invalid";

            if (scenario == "unknown-token")
                cookie = $"{cookieName}={generator.GenerateToken()}";

            if (scenario == "duplicate-cookie")
                cookie = $"{cookie}; {cookie}";

            if (scenario == "membership-revoked" ||
                scenario == "role-changed")
            {
                using var initialRequest =
                    new HttpRequestMessage(
                        HttpMethod.Get,
                        "/api/organizations");

                initialRequest.Headers.TryAddWithoutValidation(
                    "Cookie", cookie);

                using var initialResponse =
                    await client.SendAsync(initialRequest);

                Assert.Equal(
                    HttpStatusCode.OK,
                    initialResponse.StatusCode);

                using var initialJson = JsonDocument.Parse(
                    await initialResponse.Content.ReadAsStringAsync());

                var initial = Assert.Single(
                    initialJson.RootElement.EnumerateArray());

                Assert.Equal(
                    organization.Id,
                    initial.GetProperty("organizationId").GetGuid());

                Assert.Equal(
                    "Owner",
                    initial.GetProperty("role").GetString());

                if (scenario == "membership-revoked")
                    membership.IsActive = false;
                else
                    membership.Role = OrganizationRole.Viewer;

                await db.SaveChangesAsync();
            }

            using var request = new HttpRequestMessage(
                HttpMethod.Get,
                "/api/organizations");

            if (!string.IsNullOrEmpty(cookie))
            {
                request.Headers.TryAddWithoutValidation(
                    "Cookie", cookie);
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
                    unrelatedOrganization.Id.ToString("D"));

                request.Headers.TryAddWithoutValidation(
                    "X-Role", "Viewer");
            }

            using var response =
                await client.SendAsync(request);

            Assert.Equal(
                (HttpStatusCode)expectedStatus,
                response.StatusCode);

            Assert.True(
                response.Headers.CacheControl?.NoStore == true);

            if (expectedStatus != 200)
                return;

            using var json = JsonDocument.Parse(
                await response.Content.ReadAsStringAsync());

            Assert.Equal(
                JsonValueKind.Array,
                json.RootElement.ValueKind);

            var items = json.RootElement
                .EnumerateArray()
                .ToArray();

            if (scenario == "inactive-membership" ||
                scenario == "inactive-organization" ||
                scenario == "membership-revoked")
            {
                Assert.Empty(items);
                return;
            }

            Assert.Equal(
                scenario == "multiple-organizations" ? 2 : 1,
                items.Length);

            Assert.Equal(
                organization.Id,
                items[0].GetProperty("organizationId").GetGuid());

            Assert.Equal(
                organization.Name,
                items[0].GetProperty("name").GetString());

            Assert.Equal(
                scenario == "role-changed" ? "Viewer" : "Owner",
                items[0].GetProperty("role").GetString());

            Assert.Equal(
                3,
                items[0].EnumerateObject().Count());

            if (scenario == "multiple-organizations")
            {
                Assert.Equal(
                    secondOrganization.Id,
                    items[1].GetProperty("organizationId").GetGuid());

                Assert.Equal(
                    secondOrganization.Name,
                    items[1].GetProperty("name").GetString());

                Assert.Equal(
                    "Analyst",
                    items[1].GetProperty("role").GetString());

                Assert.Equal(
                    3,
                    items[1].EnumerateObject().Count());
            }

            Assert.DoesNotContain(
                items,
                item => item.GetProperty("organizationId")
                    .GetGuid() == unrelatedOrganization.Id);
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
                    (x.OrganizationId == organization.Id ||
                     x.OrganizationId == secondOrganization.Id))
                .ExecuteDeleteAsync();

            await cleanup.Users
                .Where(x => x.Id == user.Id)
                .ExecuteDeleteAsync();

            await cleanup.Organizations
                .Where(x => x.Id == organization.Id ||
                            x.Id == secondOrganization.Id ||
                            x.Id == unrelatedOrganization.Id)
                .ExecuteDeleteAsync();

            await transaction.CommitAsync();
        }
    }
}
