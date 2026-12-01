using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using StockGuard.Api.Services.Auth;
using StockGuard.Infrastructure.Data.Entities;
using StockGuard.Tests.Integration;

namespace StockGuard.Tests.Http;

internal sealed class AuthenticatedTestSession
    : IAsyncDisposable
{
    public Guid UserId { get; }

    public Guid OrganizationId { get; }

    public Guid SessionId { get; }

    public HttpClient Client { get; }

    private AuthenticatedTestSession(
        Guid userId,
        Guid organizationId,
        Guid sessionId,
        HttpClient client)
    {
        UserId = userId;
        OrganizationId = organizationId;
        SessionId = sessionId;
        Client = client;
    }

    public static async Task<AuthenticatedTestSession> CreateAsync(
        StockGuardApiFactory factory,
        Guid organizationId,
        OrganizationRole role = OrganizationRole.Owner,
        WebApplicationFactory<Program>? clientFactory = null)
    {
        ArgumentNullException.ThrowIfNull(factory);

        if (organizationId == Guid.Empty)
            throw new ArgumentException(
                "Organization ID is required.",
                nameof(organizationId));

        if (!Enum.IsDefined(role))
            throw new ArgumentOutOfRangeException(nameof(role));

        factory.VerifyDatabaseIsolation();

        await using var db =
            TestDatabase.CreateContext();

        if (db.Database.GetDbConnection().Database
            != "stockguard_test")
        {
            throw new InvalidOperationException(
                "Authenticated tests require stockguard_test.");
        }

        if (!await db.Organizations.AnyAsync(
            x => x.Id == organizationId && x.IsActive))
        {
            throw new InvalidOperationException(
                "Active test organization not found.");
        }

        var email = $"{Guid.NewGuid():N}@example.test";

        var user = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            Email = email,
            UserName = email,
            NormalizedEmail = email.ToUpperInvariant(),
            NormalizedUserName = email.ToUpperInvariant(),
            FirstName = "Authenticated",
            LastName = "Test",
            IsActive = true,
            EmailConfirmed = true,
            SecurityStamp = Guid.NewGuid().ToString("N")
        };

        var membership = new OrganizationMembership
        {
            UserId = user.Id,
            OrganizationId = organizationId,
            Role = role,
            IsActive = true
        };

        var generator = new SessionTokenGenerator();
        var token = generator.GenerateToken();

        if (!generator.TryHashToken(token, out var hash))
        {
            throw new InvalidOperationException(
                "Unable to generate test session.");
        }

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

        if (clientFactory is not null)
        {
            using var scope =
                Microsoft.Extensions.DependencyInjection
                    .ServiceProviderServiceExtensions
                    .CreateScope(clientFactory.Services);

            var context =
                Microsoft.Extensions.DependencyInjection
                    .ServiceProviderServiceExtensions
                    .GetRequiredService<
                        StockGuard.Infrastructure.Data.StockGuardDbContext>(
                            scope.ServiceProvider);

            if (context.Database.GetDbConnection().Database
                != "stockguard_test")
            {
                throw new InvalidOperationException(
                    "Custom test host must use stockguard_test.");
            }
        }

        var client = (clientFactory ?? factory).CreateClient(
            new WebApplicationFactoryClientOptions
            {
                BaseAddress = new Uri("https://localhost"),
                AllowAutoRedirect = false,
                HandleCookies = false
            });

        try
        {
            client.DefaultRequestHeaders.TryAddWithoutValidation(
                "Cookie",
                $"{SessionCookieService.CookieName}={token}");

            client.DefaultRequestHeaders.TryAddWithoutValidation(
                "Sec-Fetch-Site",
                "same-origin");

            db.Users.Add(user);
            db.OrganizationMemberships.Add(membership);
            db.UserSessions.Add(session);

            await db.SaveChangesAsync();

            return new AuthenticatedTestSession(
                user.Id,
                organizationId,
                session.Id,
                client);
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    public async Task RefreshAntiforgeryAsync(
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        using var response = await Client.GetAsync(
            "/api/auth/antiforgery",
            cancellationToken);

        if (response.StatusCode !=
            System.Net.HttpStatusCode.NoContent)
        {
            throw new InvalidOperationException(
                $"Antiforgery refresh failed: {response.StatusCode}");
        }

        var cookies = new System.Net.CookieContainer();
        var origin = new Uri("https://localhost");

        foreach (var header in
            Client.DefaultRequestHeaders.GetValues("Cookie"))
        {
            foreach (var pair in header.Split(
                ';',
                StringSplitOptions.RemoveEmptyEntries))
            {
                cookies.SetCookies(origin, pair.Trim());
            }
        }

        if (!response.Headers.TryGetValues(
            "Set-Cookie", out var setCookies))
        {
            throw new InvalidOperationException(
                "Antiforgery cookies were not returned.");
        }

        foreach (var header in setCookies)
        {
            cookies.SetCookies(origin, header);
        }

        var requestToken = cookies.GetCookies(origin)[
            AntiforgeryTokenService.RequestCookieName]?.Value;

        var securityCookie = cookies.GetCookies(origin)[
            "__Host-StockGuard.Antiforgery"]?.Value;

        var sessionCookie = cookies.GetCookies(origin)[
            SessionCookieService.CookieName]?.Value;

        if (string.IsNullOrWhiteSpace(requestToken) ||
            string.IsNullOrWhiteSpace(securityCookie) ||
            string.IsNullOrWhiteSpace(sessionCookie))
        {
            throw new InvalidOperationException(
                "Required security cookies are missing.");
        }

        Client.DefaultRequestHeaders.Remove("Cookie");

        Client.DefaultRequestHeaders.TryAddWithoutValidation(
            "Cookie",
            cookies.GetCookieHeader(origin));

        Client.DefaultRequestHeaders.Remove(
            AntiforgeryTokenService.RequestHeaderName);

        Client.DefaultRequestHeaders.TryAddWithoutValidation(
            AntiforgeryTokenService.RequestHeaderName,
            requestToken);
    }

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();

        await using var db =
            TestDatabase.CreateContext();

        if (db.Database.GetDbConnection().Database
            != "stockguard_test")
        {
            throw new InvalidOperationException(
                "Test cleanup requires stockguard_test.");
        }

        await using var transaction =
            await db.Database.BeginTransactionAsync();

        await db.UserSessions
            .Where(x => x.Id == SessionId &&
                        x.UserId == UserId)
            .ExecuteDeleteAsync();

        await db.OrganizationMemberships
            .Where(x => x.UserId == UserId &&
                        x.OrganizationId == OrganizationId)
            .ExecuteDeleteAsync();

        await db.Users
            .Where(x => x.Id == UserId)
            .ExecuteDeleteAsync();

        await transaction.CommitAsync();
    }
}
