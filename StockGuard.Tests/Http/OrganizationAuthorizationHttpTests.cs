using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using StockGuard.Api.Services.Auth;
using StockGuard.Infrastructure.Data.Entities;
using StockGuard.Tests.Integration;
using Xunit;

namespace StockGuard.Tests.Http;

public sealed class OrganizationAuthorizationHttpTests
    : IClassFixture<StockGuardApiFactory>
{
    private readonly StockGuardApiFactory _factory;

    public OrganizationAuthorizationHttpTests(
        StockGuardApiFactory factory)
    {
        _factory = factory;
    }

    private WebApplicationFactory<Program> CreateProbeFactory()
    {
        return _factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureTestServices(services =>
            {
                services.AddControllers()
                    .AddApplicationPart(
                        typeof(OrganizationAuthorizationProbeController)
                            .Assembly);
            });
        });
    }

    private static HttpClient CreateClient(
        WebApplicationFactory<Program> factory)
    {
        return factory.CreateClient(
            new WebApplicationFactoryClientOptions
            {
                BaseAddress = new Uri("https://localhost"),
                AllowAutoRedirect = false,
                HandleCookies = false
            });
    }

    public static IEnumerable<object[]> RoleCases()
    {
        var roles = new[]
        {
            OrganizationRole.Viewer,
            OrganizationRole.Analyst,
            OrganizationRole.Admin,
            OrganizationRole.Owner
        };

        var endpoints = new[]
        {
            "dashboard",
            "audits",
            "integrations",
            "ownership"
        };

        for (var role = 0; role < roles.Length; role++)
        {
            for (var endpoint = 0;
                endpoint < endpoints.Length;
                endpoint++)
            {
                yield return new object[]
                {
                    roles[role],
                    endpoints[endpoint],
                    role >= endpoint
                        ? HttpStatusCode.OK
                        : HttpStatusCode.Forbidden
                };
            }
        }
    }

    [Theory]
    [MemberData(nameof(RoleCases))]
    public async Task HttpAuthorization_EnforcesRolePermissions(
        OrganizationRole role,
        string endpoint,
        HttpStatusCode expectedStatus)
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
            FirstName = "HTTP",
            LastName = "Authorization",
            IsActive = true,
            EmailConfirmed = true,
            SecurityStamp = Guid.NewGuid().ToString("N")
        };

        var organization = new Organization
        {
            Id = Guid.NewGuid(),
            Name = $"HTTP Authorization {Guid.NewGuid():N}",
            IsActive = true
        };

        var membership = new OrganizationMembership
        {
            UserId = user.Id,
            OrganizationId = organization.Id,
            Role = role,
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

        db.Users.Add(user);
        db.Organizations.Add(organization);
        db.OrganizationMemberships.Add(membership);
        db.UserSessions.Add(session);

        try
        {
            await db.SaveChangesAsync();

            using var factory = CreateProbeFactory();

            using var scope =
                factory.Services.CreateScope();

            var testDb = scope.ServiceProvider
                .GetRequiredService<
                    StockGuard.Infrastructure.Data.StockGuardDbContext>();

            Assert.Equal(
                "stockguard_test",
                testDb.Database.GetDbConnection().Database);

            using var client = CreateClient(factory);

            using var request = new HttpRequestMessage(
                HttpMethod.Get,
                $"/api/test-only/organizations/{organization.Id:D}/{endpoint}");

            request.Headers.TryAddWithoutValidation(
                "Cookie",
                $"{SessionCookieService.CookieName}={token}");

            using var response =
                await client.SendAsync(request);

            Assert.Equal(
                expectedStatus,
                response.StatusCode);

            if (expectedStatus == HttpStatusCode.OK)
            {
                var body =
                    await response.Content.ReadAsStringAsync();

                using var json =
                    System.Text.Json.JsonDocument.Parse(body);

                Assert.True(
                    json.RootElement
                        .GetProperty("authorized")
                        .GetBoolean());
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
    [InlineData("dashboard")]
    [InlineData("audits")]
    [InlineData("integrations")]
    [InlineData("ownership")]
    public async Task AnonymousRequest_IsUnauthorized(
        string endpoint)
    {
        _factory.VerifyDatabaseIsolation();

        using var factory = CreateProbeFactory();

        using var client = CreateClient(factory);

        using var response = await client.GetAsync(
            $"/api/test-only/organizations/{Guid.NewGuid():D}/{endpoint}");

        Assert.Equal(
            HttpStatusCode.Unauthorized,
            response.StatusCode);
    }

    [Theory]
    [InlineData("dashboard")]
    [InlineData("audits")]
    [InlineData("integrations")]
    [InlineData("ownership")]
    public async Task NormalHost_DoesNotExposeProbeEndpoints(
        string endpoint)
    {
        _factory.VerifyDatabaseIsolation();

        using var client = CreateClient(_factory);

        using var response = await client.GetAsync(
            $"/api/test-only/organizations/{Guid.NewGuid():D}/{endpoint}");

        Assert.Equal(
            HttpStatusCode.NotFound,
            response.StatusCode);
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
    [InlineData("inactive-membership", 403)]
    [InlineData("inactive-organization", 403)]
    [InlineData("cross-tenant", 403)]
    [InlineData("malformed-organization", 403)]
    [InlineData("empty-organization", 403)]
    [InlineData("forged-role-header", 403)]
    [InlineData("forged-organization-header", 403)]
    [InlineData("membership-revoked", 403)]
    [InlineData("role-downgraded", 403)]
    public async Task HttpAuthorization_RejectsSecurityAttacks(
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
            FirstName = "HTTP",
            LastName = "Security",
            IsActive = scenario != "inactive-user",
            EmailConfirmed = scenario != "unconfirmed-user",
            SecurityStamp = Guid.NewGuid().ToString("N")
        };

        var organization = new Organization
        {
            Id = Guid.NewGuid(),
            Name = $"Security {Guid.NewGuid():N}",
            IsActive = scenario != "inactive-organization"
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
            Role = scenario == "forged-role-header"
                ? OrganizationRole.Viewer
                : OrganizationRole.Owner,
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
            session.IdleExpiresAtUtc =
                now.AddMinutes(-10);
        }

        if (scenario == "expired-absolute")
        {
            session.IdleExpiresAtUtc =
                now.AddMinutes(-20);

            session.AbsoluteExpiresAtUtc =
                now.AddMinutes(-10);
        }

        if (scenario == "revoked-session")
        {
            session.RevokedAtUtc =
                now.AddMinutes(-1);
        }

        db.Users.Add(user);

        db.Organizations.AddRange(
            organization,
            unrelatedOrganization);

        db.OrganizationMemberships.Add(membership);

        db.UserSessions.Add(session);

        try
        {
            await db.SaveChangesAsync();

            using var factory = CreateProbeFactory();

            using var scope =
                factory.Services.CreateScope();

            var testDb = scope.ServiceProvider
                .GetRequiredService<
                    StockGuard.Infrastructure.Data.StockGuardDbContext>();

            Assert.Equal(
                "stockguard_test",
                testDb.Database.GetDbConnection().Database);

            using var client = CreateClient(factory);

            var organizationId =
                organization.Id.ToString("D");

            var endpoint = "dashboard";

            var cookieName =
                SessionCookieService.CookieName;

            var cookie = $"{cookieName}={token}";

            switch (scenario)
            {
                case "missing-cookie":
                    cookie = "";
                    break;

                case "invalid-token":
                    cookie = $"{cookieName}=invalid";
                    break;

                case "unknown-token":
                    cookie =
                        $"{cookieName}={generator.GenerateToken()}";
                    break;

                case "duplicate-cookie":
                    cookie = $"{cookie}; {cookie}";
                    break;

                case "cross-tenant":
                case "forged-organization-header":
                    organizationId =
                        unrelatedOrganization.Id.ToString("D");
                    break;

                case "malformed-organization":
                    organizationId = "invalid";
                    break;

                case "empty-organization":
                    organizationId = Guid.Empty.ToString("D");
                    break;

                case "forged-role-header":
                case "role-downgraded":
                    endpoint = "ownership";
                    break;
            }

            if (scenario == "membership-revoked" ||
                scenario == "role-downgraded")
            {
                using var initialRequest =
                    new HttpRequestMessage(
                        HttpMethod.Get,
                        $"/api/test-only/organizations/{organizationId}/{endpoint}");

                initialRequest.Headers.TryAddWithoutValidation(
                    "Cookie",
                    cookie);

                using var initialResponse =
                    await client.SendAsync(initialRequest);

                Assert.Equal(
                    HttpStatusCode.OK,
                    initialResponse.StatusCode);

                if (scenario == "membership-revoked")
                {
                    membership.IsActive = false;
                }
                else
                {
                    membership.Role = OrganizationRole.Viewer;
                }

                await db.SaveChangesAsync();
            }

            using var request =
                new HttpRequestMessage(
                    HttpMethod.Get,
                    $"/api/test-only/organizations/{organizationId}/{endpoint}");

            if (!string.IsNullOrEmpty(cookie))
            {
                request.Headers.TryAddWithoutValidation(
                    "Cookie",
                    cookie);
            }

            if (scenario == "forged-role-header")
            {
                request.Headers.TryAddWithoutValidation(
                    "X-Role",
                    "Owner");
            }

            if (scenario == "forged-organization-header")
            {
                request.Headers.TryAddWithoutValidation(
                    "X-Organization-Id",
                    organization.Id.ToString("D"));
            }

            using var response =
                await client.SendAsync(request);

            Assert.Equal(
                (HttpStatusCode)expectedStatus,
                response.StatusCode);

            if (expectedStatus == 200)
            {
                var body =
                    await response.Content.ReadAsStringAsync();

                using var json =
                    System.Text.Json.JsonDocument.Parse(body);

                Assert.True(
                    json.RootElement
                        .GetProperty("authorized")
                        .GetBoolean());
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
                .Where(x =>
                    x.Id == organization.Id ||
                    x.Id == unrelatedOrganization.Id)
                .ExecuteDeleteAsync();

            await transaction.CommitAsync();
        }
    }
}
