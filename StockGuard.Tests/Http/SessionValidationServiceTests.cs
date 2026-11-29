using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using StockGuard.Api.Dtos.Auth;
using StockGuard.Api.Services.Auth;
using StockGuard.Infrastructure.Data;
using StockGuard.Infrastructure.Data.Entities;
using Xunit;

namespace StockGuard.Tests.Http;

public sealed class SessionValidationServiceTests
    : IClassFixture<StockGuardApiFactory>
{
    private readonly StockGuardApiFactory _factory;

    private const string TestPassword =
        "secure validation integration test passphrase";

    public SessionValidationServiceTests(
        StockGuardApiFactory factory)
    {
        _factory = factory;
    }

    private static StockGuardDbContext VerifyDatabase(
        IServiceProvider services)
    {
        var context = services
            .GetRequiredService<StockGuardDbContext>();

        Assert.Equal(
            "stockguard_test",
            context.Database.GetDbConnection().Database);

        return context;
    }

    private async Task WithSessionAsync(
        Func<Guid, Guid, string, Task> test)
    {
        using var scope = _factory.Services.CreateScope();

        VerifyDatabase(scope.ServiceProvider);

        var manager = scope.ServiceProvider
            .GetRequiredService<UserManager<ApplicationUser>>();

        var email = $"{Guid.NewGuid():N}@example.test";

        var user = new ApplicationUser
        {
            Email = email,
            UserName = email,
            FirstName = "Validation",
            LastName = "Test",
            EmailConfirmed = true,
            IsActive = true
        };

        var created = await manager.CreateAsync(
            user,
            TestPassword);

        Assert.True(created.Succeeded);

        try
        {
            using var loginScope =
                _factory.Services.CreateScope();

            VerifyDatabase(loginScope.ServiceProvider);

            var loginService = loginScope.ServiceProvider
                .GetRequiredService<LoginService>();

            var login = await loginService
                .VerifyCredentialsAsync(
                    new LoginRequest
                    {
                        Email = email,
                        Password = TestPassword
                    });

            Assert.True(login.Succeeded);

            using var creationScope =
                _factory.Services.CreateScope();

            VerifyDatabase(creationScope.ServiceProvider);

            var creationService =
                creationScope.ServiceProvider
                    .GetRequiredService<SessionCreationService>();

            var session = await creationService
                .CreateAsync(login, false);

            Assert.True(session.Succeeded);
            Assert.NotNull(session.SessionId);

            var property = typeof(SessionCreationResult)
                .GetProperty(
                    "Token",
                    System.Reflection.BindingFlags.Instance |
                    System.Reflection.BindingFlags.NonPublic);

            Assert.NotNull(property);

            var token = Assert.IsType<string>(
                property.GetValue(session));

            await test(
                user.Id,
                session.SessionId.Value,
                token);
        }
        finally
        {
            using var cleanup =
                _factory.Services.CreateScope();

            var context = VerifyDatabase(
                cleanup.ServiceProvider);

            await context.UserSessions
                .Where(x => x.UserId == user.Id)
                .ExecuteDeleteAsync();

            var cleanupManager = cleanup.ServiceProvider
                .GetRequiredService<UserManager<ApplicationUser>>();

            var stored = await cleanupManager.FindByIdAsync(
                user.Id.ToString());

            if (stored is not null)
            {
                Assert.True(
                    (await cleanupManager.DeleteAsync(stored))
                    .Succeeded);
            }
        }
    }

    private async Task<SessionValidationResult> ValidateAsync(
        string? token)
    {
        using var scope = _factory.Services.CreateScope();

        VerifyDatabase(scope.ServiceProvider);

        var service = scope.ServiceProvider
            .GetRequiredService<SessionValidationService>();

        return await service.ValidateAsync(token);
    }

    private static void AssertRejected(
        SessionValidationResult result)
    {
        Assert.False(result.Succeeded);
        Assert.Null(result.UserId);
        Assert.Null(result.SessionId);
        Assert.Null(result.IdleExpiresAtUtc);
        Assert.Null(result.AbsoluteExpiresAtUtc);
    }

    [Fact]
    public void SessionValidationService_CanBeResolved()
    {
        using var scope = _factory.Services.CreateScope();

        VerifyDatabase(scope.ServiceProvider);

        Assert.NotNull(
            scope.ServiceProvider
                .GetRequiredService<SessionValidationService>());
    }

    [Fact]
    public async Task ValidSession_ReturnsAuthenticatedIdentity()
    {
        await WithSessionAsync(async (userId, sessionId, token) =>
        {
            var result = await ValidateAsync(token);

            Assert.True(result.Succeeded);
            Assert.Equal<Guid?>(userId, result.UserId);
            Assert.Equal<Guid?>(sessionId, result.SessionId);

            Assert.NotNull(result.IdleExpiresAtUtc);
            Assert.NotNull(result.AbsoluteExpiresAtUtc);

            Assert.True(
                result.IdleExpiresAtUtc.Value >
                DateTime.UtcNow);

            Assert.True(
                result.AbsoluteExpiresAtUtc.Value >=
                result.IdleExpiresAtUtc.Value);
        });
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("invalid-token")]
    [InlineData(" ")]
    public async Task MalformedToken_IsRejected(string? token)
    {
        AssertRejected(await ValidateAsync(token));
    }

    [Fact]
    public async Task UnknownToken_IsRejected()
    {
        var generator = new SessionTokenGenerator();

        var token = generator.GenerateToken();

        AssertRejected(await ValidateAsync(token));
    }

    [Fact]
    public async Task RevokedSession_IsRejected()
    {
        await WithSessionAsync(async (_, sessionId, token) =>
        {
            using (var scope = _factory.Services.CreateScope())
            {
                var context = VerifyDatabase(
                    scope.ServiceProvider);

                var session = await context.UserSessions
                    .SingleAsync(x => x.Id == sessionId);

                session.RevokedAtUtc = DateTime.UtcNow;

                await context.SaveChangesAsync();
            }

            AssertRejected(await ValidateAsync(token));
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExpiredSession_IsRejected(
        bool absoluteExpired)
    {
        await WithSessionAsync(async (_, sessionId, token) =>
        {
            using (var scope = _factory.Services.CreateScope())
            {
                var context = VerifyDatabase(
                    scope.ServiceProvider);

                var session = await context.UserSessions
                    .SingleAsync(x => x.Id == sessionId);

                var now = DateTime.UtcNow;

                session.CreatedAtUtc = now.AddDays(-2);
                session.LastSeenAtUtc = now.AddDays(-1);
                session.IdleExpiresAtUtc = now.AddMinutes(-5);

                session.AbsoluteExpiresAtUtc =
                    absoluteExpired
                        ? now.AddMinutes(-1)
                        : now.AddHours(1);

                await context.SaveChangesAsync();
            }

            AssertRejected(await ValidateAsync(token));
        });
    }

    [Theory]
    [InlineData("Disabled")]
    [InlineData("Unconfirmed")]
    [InlineData("SecurityStamp")]
    [InlineData("MfaEnabled")]
    [InlineData("Locked")]
    public async Task InvalidAccount_RejectsExistingSession(
        string scenario)
    {
        await WithSessionAsync(async (userId, _, token) =>
        {
            using (var scope = _factory.Services.CreateScope())
            {
                var context = VerifyDatabase(
                    scope.ServiceProvider);

                var user = await context.Users
                    .SingleAsync(x => x.Id == userId);

                switch (scenario)
                {
                    case "Disabled":
                        user.IsActive = false;
                        break;

                    case "Unconfirmed":
                        user.EmailConfirmed = false;
                        break;

                    case "SecurityStamp":
                        user.SecurityStamp =
                            Guid.NewGuid().ToString("N");
                        break;

                    case "MfaEnabled":
                        user.TwoFactorEnabled = true;
                        break;

                    case "Locked":
                        user.LockoutEnabled = true;
                        user.LockoutEnd =
                            DateTimeOffset.UtcNow.AddMinutes(15);
                        break;

                    default:
                        throw new ArgumentOutOfRangeException(
                            nameof(scenario));
                }

                await context.SaveChangesAsync();
            }

            AssertRejected(await ValidateAsync(token));
        });
    }

    [Fact]
    public async Task TamperedToken_IsRejected()
    {
        await WithSessionAsync(async (_, _, token) =>
        {
            var replacement = token[0] == 'A'
                ? 'B'
                : 'A';

            var tampered =
                replacement + token.Substring(1);

            AssertRejected(
                await ValidateAsync(tampered));

            Assert.True(
                (await ValidateAsync(token)).Succeeded);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FutureTimestamp_IsRejected(
        bool futureCreation)
    {
        await WithSessionAsync(async (_, sessionId, token) =>
        {
            using (var scope = _factory.Services.CreateScope())
            {
                var context = VerifyDatabase(
                    scope.ServiceProvider);

                var session = await context.UserSessions
                    .SingleAsync(x => x.Id == sessionId);

                var now = DateTime.UtcNow;

                session.CreatedAtUtc = futureCreation
                    ? now.AddMinutes(5)
                    : now.AddMinutes(-5);

                session.LastSeenAtUtc =
                    now.AddMinutes(10);

                session.IdleExpiresAtUtc =
                    now.AddMinutes(40);

                session.AbsoluteExpiresAtUtc =
                    now.AddHours(12);

                await context.SaveChangesAsync();
            }

            AssertRejected(
                await ValidateAsync(token));
        });
    }

    [Fact]
    public async Task CancelledValidation_ThrowsCancellation()
    {
        await WithSessionAsync(async (_, _, token) =>
        {
            using var scope =
                _factory.Services.CreateScope();

            VerifyDatabase(scope.ServiceProvider);

            var service = scope.ServiceProvider
                .GetRequiredService<SessionValidationService>();

            using var cancellation =
                new CancellationTokenSource();

            cancellation.Cancel();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(
                () => service.ValidateAsync(
                    token,
                    cancellation.Token));
        });
    }

    [Fact]
    public async Task Validation_DoesNotModifySession()
    {
        await WithSessionAsync(async (_, sessionId, token) =>
        {
            using var scope =
                _factory.Services.CreateScope();

            var context = VerifyDatabase(
                scope.ServiceProvider);

            var before = await context.UserSessions
                .AsNoTracking()
                .SingleAsync(x => x.Id == sessionId);

            Assert.True(
                (await ValidateAsync(token)).Succeeded);

            Assert.True(
                (await ValidateAsync(token)).Succeeded);

            var after = await context.UserSessions
                .AsNoTracking()
                .SingleAsync(x => x.Id == sessionId);

            Assert.Equal(before.Id, after.Id);
            Assert.Equal(before.UserId, after.UserId);
            Assert.Equal(before.TokenHash, after.TokenHash);
            Assert.Equal(before.SecurityStamp, after.SecurityStamp);
            Assert.Equal(before.CreatedAtUtc, after.CreatedAtUtc);
            Assert.Equal(before.LastSeenAtUtc, after.LastSeenAtUtc);
            Assert.Equal(before.IdleExpiresAtUtc, after.IdleExpiresAtUtc);
            Assert.Equal(before.AbsoluteExpiresAtUtc, after.AbsoluteExpiresAtUtc);
            Assert.Equal(before.RevokedAtUtc, after.RevokedAtUtc);
            Assert.Equal(before.RememberMe, after.RememberMe);
        });
    }


    private async Task<SessionValidationResult> RenewAsync(
        string? token)
    {
        using var scope = _factory.Services.CreateScope();

        VerifyDatabase(scope.ServiceProvider);

        var service = scope.ServiceProvider
            .GetRequiredService<SessionRenewalService>();

        return await service.RenewAsync(token);
    }

    [Fact]
    public void SessionRenewalService_CanBeResolved()
    {
        using var scope = _factory.Services.CreateScope();

        VerifyDatabase(scope.ServiceProvider);

        Assert.NotNull(
            scope.ServiceProvider
                .GetRequiredService<SessionRenewalService>());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Renewal_ExtendsIdleExpiration(
        bool rememberMe)
    {
        await WithSessionAsync(async (userId, sessionId, token) =>
        {
            using var scope = _factory.Services.CreateScope();

            var context = VerifyDatabase(
                scope.ServiceProvider);

            var session = await context.UserSessions
                .SingleAsync(x => x.Id == sessionId);

            var now = DateTime.UtcNow;

            session.CreatedAtUtc = now.AddHours(-1);
            session.LastSeenAtUtc = now.AddMinutes(-20);
            session.IdleExpiresAtUtc = now.AddMinutes(10);
            session.RememberMe = rememberMe;

            session.AbsoluteExpiresAtUtc = rememberMe
                ? session.CreatedAtUtc.AddDays(30)
                : session.CreatedAtUtc.AddHours(12);

            await context.SaveChangesAsync();

            await context.Entry(session).ReloadAsync();


            var oldIdle = session.IdleExpiresAtUtc;
            var oldAbsolute = session.AbsoluteExpiresAtUtc;
            var oldLastSeen = session.LastSeenAtUtc;
            var oldHash = session.TokenHash;

            var before = DateTime.UtcNow;

            var result = await RenewAsync(token);

            var after = DateTime.UtcNow;

            Assert.True(result.Succeeded);

            Assert.Equal<Guid?>(userId, result.UserId);
            Assert.Equal<Guid?>(sessionId, result.SessionId);

            await context.Entry(session).ReloadAsync();

            Assert.True(
                session.IdleExpiresAtUtc > oldIdle);

            Assert.True(
                session.LastSeenAtUtc > oldLastSeen);

            Assert.Equal(
                oldAbsolute,
                session.AbsoluteExpiresAtUtc);

            Assert.Equal(oldHash, session.TokenHash);

            var lifetime = rememberMe
                ? TimeSpan.FromDays(7)
                : TimeSpan.FromMinutes(30);

            Assert.InRange(
                session.IdleExpiresAtUtc,
                before.Add(lifetime).AddMilliseconds(-1),
                after.Add(lifetime).AddMilliseconds(1));
        });
    }

    [Fact]
    public async Task Renewal_CannotExceedAbsoluteExpiration()
    {
        await WithSessionAsync(async (_, sessionId, token) =>
        {
            using var scope = _factory.Services.CreateScope();

            var context = VerifyDatabase(
                scope.ServiceProvider);

            var session = await context.UserSessions
                .SingleAsync(x => x.Id == sessionId);

            var now = DateTime.UtcNow;

            session.CreatedAtUtc = now.AddHours(-11);
            session.LastSeenAtUtc = now.AddMinutes(-10);
            session.IdleExpiresAtUtc = now.AddMinutes(2);
            session.AbsoluteExpiresAtUtc = now.AddMinutes(5);

            await context.SaveChangesAsync();

            await context.Entry(session).ReloadAsync();

            var absolute = session.AbsoluteExpiresAtUtc;

            var result = await RenewAsync(token);

            Assert.True(result.Succeeded);

            await context.Entry(session).ReloadAsync();

            Assert.Equal(
                absolute,
                session.IdleExpiresAtUtc);

            Assert.Equal(
                absolute,
                session.AbsoluteExpiresAtUtc);
        });
    }

    [Theory]
    [InlineData("Expired")]
    [InlineData("Revoked")]
    [InlineData("SecurityStamp")]
    [InlineData("Disabled")]
    [InlineData("Unconfirmed")]
    [InlineData("Locked")]
    [InlineData("MfaEnabled")]
    public async Task InvalidSession_CannotBeRenewed(
        string scenario)
    {
        await WithSessionAsync(async (userId, sessionId, token) =>
        {
            using var scope = _factory.Services.CreateScope();

            var context = VerifyDatabase(
                scope.ServiceProvider);

            var session = await context.UserSessions
                .SingleAsync(x => x.Id == sessionId);

            var user = await context.Users
                .SingleAsync(x => x.Id == userId);

            var now = DateTime.UtcNow;

            switch (scenario)
            {
                case "Expired":
                    session.CreatedAtUtc = now.AddHours(-2);
                    session.LastSeenAtUtc = now.AddHours(-1);
                    session.IdleExpiresAtUtc = now.AddMinutes(-5);
                    break;

                case "Revoked":
                    session.RevokedAtUtc = now;
                    break;

                case "SecurityStamp":
                    user.SecurityStamp =
                        Guid.NewGuid().ToString("N");
                    break;

                case "Disabled":
                    user.IsActive = false;
                    break;

                case "Unconfirmed":
                    user.EmailConfirmed = false;
                    break;

                case "Locked":
                    user.LockoutEnabled = true;
                    user.LockoutEnd =
                        DateTimeOffset.UtcNow.AddMinutes(15);
                    break;

                case "MfaEnabled":
                    user.TwoFactorEnabled = true;
                    break;

                default:
                    throw new ArgumentOutOfRangeException(
                        nameof(scenario));
            }

            await context.SaveChangesAsync();

            await context.Entry(session).ReloadAsync();

            var oldIdle = session.IdleExpiresAtUtc;
            var oldLastSeen = session.LastSeenAtUtc;
            var oldAbsolute = session.AbsoluteExpiresAtUtc;
            var oldRevocation = session.RevokedAtUtc;

            AssertRejected(await RenewAsync(token));

            await context.Entry(session).ReloadAsync();

            Assert.Equal(oldIdle, session.IdleExpiresAtUtc);
            Assert.Equal(oldLastSeen, session.LastSeenAtUtc);
            Assert.Equal(oldAbsolute, session.AbsoluteExpiresAtUtc);
            Assert.Equal(oldRevocation, session.RevokedAtUtc);
        });
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("invalid-token")]
    public async Task MalformedToken_CannotBeRenewed(
        string? token)
    {
        AssertRejected(await RenewAsync(token));
    }

    [Fact]
    public async Task UnknownToken_CannotBeRenewed()
    {
        var generator = new SessionTokenGenerator();

        AssertRejected(
            await RenewAsync(generator.GenerateToken()));
    }


    [Fact]
    public async Task ConcurrentRenewals_PreserveSessionIntegrity()
    {
        await WithSessionAsync(async (userId, sessionId, token) =>
        {
            using var scope = _factory.Services.CreateScope();

            var context = VerifyDatabase(
                scope.ServiceProvider);

            var before = await context.UserSessions
                .AsNoTracking()
                .SingleAsync(x => x.Id == sessionId);

            var requests = Enumerable.Range(0, 10)
                .Select(_ => RenewAsync(token))
                .ToArray();

            var results = await Task.WhenAll(requests);

            Assert.All(results, result =>
            {
                Assert.True(result.Succeeded);
                Assert.Equal<Guid?>(userId, result.UserId);
                Assert.Equal<Guid?>(sessionId, result.SessionId);
                Assert.NotNull(result.IdleExpiresAtUtc);

                Assert.True(
                    result.IdleExpiresAtUtc.Value <=
                    before.AbsoluteExpiresAtUtc);
            });

            var after = await context.UserSessions
                .AsNoTracking()
                .SingleAsync(x => x.Id == sessionId);

            Assert.Equal(before.Id, after.Id);
            Assert.Equal(before.TokenHash, after.TokenHash);
            Assert.Equal(before.SecurityStamp, after.SecurityStamp);

            Assert.Equal(
                before.AbsoluteExpiresAtUtc,
                after.AbsoluteExpiresAtUtc);

            Assert.True(
                after.LastSeenAtUtc >= before.LastSeenAtUtc);

            Assert.True(
                after.IdleExpiresAtUtc >= before.IdleExpiresAtUtc);

            Assert.True(
                after.IdleExpiresAtUtc <= after.AbsoluteExpiresAtUtc);

            Assert.Null(after.RevokedAtUtc);

            Assert.Equal(
                1,
                await context.UserSessions.CountAsync(
                    x => x.UserId == userId));
        });
    }

    [Fact]
    public async Task CancelledRenewal_DoesNotModifySession()
    {
        await WithSessionAsync(async (_, sessionId, token) =>
        {
            using var scope = _factory.Services.CreateScope();

            var context = VerifyDatabase(
                scope.ServiceProvider);

            var before = await context.UserSessions
                .AsNoTracking()
                .SingleAsync(x => x.Id == sessionId);

            var service = scope.ServiceProvider
                .GetRequiredService<SessionRenewalService>();

            using var cancellation =
                new CancellationTokenSource();

            cancellation.Cancel();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(
                () => service.RenewAsync(
                    token,
                    cancellation.Token));

            var after = await context.UserSessions
                .AsNoTracking()
                .SingleAsync(x => x.Id == sessionId);

            Assert.Equal(
                before.LastSeenAtUtc,
                after.LastSeenAtUtc);

            Assert.Equal(
                before.IdleExpiresAtUtc,
                after.IdleExpiresAtUtc);

            Assert.Equal(
                before.AbsoluteExpiresAtUtc,
                after.AbsoluteExpiresAtUtc);

            Assert.Equal(
                before.TokenHash,
                after.TokenHash);

            Assert.Equal(
                before.RevokedAtUtc,
                after.RevokedAtUtc);
        });
    }

    [Fact]
    public async Task TamperedToken_CannotRenewSession()
    {
        await WithSessionAsync(async (_, sessionId, token) =>
        {
            using var scope = _factory.Services.CreateScope();

            var context = VerifyDatabase(
                scope.ServiceProvider);

            var before = await context.UserSessions
                .AsNoTracking()
                .SingleAsync(x => x.Id == sessionId);

            var replacement = token[0] == 'A'
                ? 'B'
                : 'A';

            var tampered =
                replacement + token.Substring(1);

            AssertRejected(await RenewAsync(tampered));

            var after = await context.UserSessions
                .AsNoTracking()
                .SingleAsync(x => x.Id == sessionId);

            Assert.Equal(
                before.LastSeenAtUtc,
                after.LastSeenAtUtc);

            Assert.Equal(
                before.IdleExpiresAtUtc,
                after.IdleExpiresAtUtc);

            Assert.Equal(
                before.TokenHash,
                after.TokenHash);

            Assert.True(
                (await ValidateAsync(token)).Succeeded);
        });
    }

    [Fact]
    public async Task SecurityStampChange_PreventsFurtherRenewal()
    {
        await WithSessionAsync(async (userId, sessionId, token) =>
        {
            Assert.True(
                (await RenewAsync(token)).Succeeded);

            using var scope = _factory.Services.CreateScope();

            var context = VerifyDatabase(
                scope.ServiceProvider);

            var user = await context.Users
                .SingleAsync(x => x.Id == userId);

            user.SecurityStamp =
                Guid.NewGuid().ToString("N");

            await context.SaveChangesAsync();

            var before = await context.UserSessions
                .AsNoTracking()
                .SingleAsync(x => x.Id == sessionId);

            AssertRejected(await RenewAsync(token));
            AssertRejected(await ValidateAsync(token));

            var after = await context.UserSessions
                .AsNoTracking()
                .SingleAsync(x => x.Id == sessionId);

            Assert.Equal(
                before.LastSeenAtUtc,
                after.LastSeenAtUtc);

            Assert.Equal(
                before.IdleExpiresAtUtc,
                after.IdleExpiresAtUtc);

            Assert.Equal(
                before.SecurityStamp,
                after.SecurityStamp);
        });
    }


    [Fact]
    public async Task RecentActivity_SkipsRenewalWrite()
    {
        await WithSessionAsync(async (_, sessionId, token) =>
        {
            using var scope = _factory.Services.CreateScope();

            var context = VerifyDatabase(
                scope.ServiceProvider);

            var before = await context.UserSessions
                .AsNoTracking()
                .SingleAsync(x => x.Id == sessionId);

            for (var i = 0; i < 5; i++)
            {
                var result = await RenewAsync(token);

                Assert.True(result.Succeeded);

                Assert.Equal<DateTime?>(
                    before.IdleExpiresAtUtc,
                    result.IdleExpiresAtUtc);
            }

            var after = await context.UserSessions
                .AsNoTracking()
                .SingleAsync(x => x.Id == sessionId);

            Assert.Equal(
                before.LastSeenAtUtc,
                after.LastSeenAtUtc);

            Assert.Equal(
                before.IdleExpiresAtUtc,
                after.IdleExpiresAtUtc);

            Assert.Equal(
                before.AbsoluteExpiresAtUtc,
                after.AbsoluteExpiresAtUtc);

            Assert.Equal(
                before.TokenHash,
                after.TokenHash);
        });
    }

    [Fact]
    public async Task OlderActivity_TriggersRenewal()
    {
        await WithSessionAsync(async (_, sessionId, token) =>
        {
            using var scope = _factory.Services.CreateScope();

            var context = VerifyDatabase(
                scope.ServiceProvider);

            var session = await context.UserSessions
                .SingleAsync(x => x.Id == sessionId);

            var now = DateTime.UtcNow;

            session.CreatedAtUtc = now.AddHours(-1);
            session.LastSeenAtUtc = now.AddMinutes(-6);
            session.IdleExpiresAtUtc = now.AddMinutes(24);

            await context.SaveChangesAsync();

            await context.Entry(session).ReloadAsync();

            var oldIdle = session.IdleExpiresAtUtc;
            var oldActivity = session.LastSeenAtUtc;

            Assert.True(
                (await RenewAsync(token)).Succeeded);

            await context.Entry(session).ReloadAsync();

            Assert.True(
                session.IdleExpiresAtUtc > oldIdle);

            Assert.True(
                session.LastSeenAtUtc > oldActivity);
        });
    }

    [Fact]
    public async Task NearExpiration_BypassesRenewalInterval()
    {
        await WithSessionAsync(async (_, sessionId, token) =>
        {
            using var scope = _factory.Services.CreateScope();

            var context = VerifyDatabase(
                scope.ServiceProvider);

            var session = await context.UserSessions
                .SingleAsync(x => x.Id == sessionId);

            var now = DateTime.UtcNow;

            session.CreatedAtUtc = now.AddHours(-1);
            session.LastSeenAtUtc = now.AddMinutes(-1);
            session.IdleExpiresAtUtc = now.AddMinutes(2);

            await context.SaveChangesAsync();

            await context.Entry(session).ReloadAsync();

            var oldIdle = session.IdleExpiresAtUtc;

            Assert.True(
                (await RenewAsync(token)).Succeeded);

            await context.Entry(session).ReloadAsync();

            Assert.True(
                session.IdleExpiresAtUtc > oldIdle);

            Assert.True(
                session.IdleExpiresAtUtc <=
                session.AbsoluteExpiresAtUtc);
        });
    }

    private sealed class RenewalFailureInterceptor :
        Microsoft.EntityFrameworkCore.Diagnostics.SaveChangesInterceptor
    {
        public bool Triggered { get; private set; }

        public override ValueTask<int> SavedChangesAsync(
            Microsoft.EntityFrameworkCore.Diagnostics.SaveChangesCompletedEventData eventData,
            int result,
            CancellationToken cancellationToken = default)
        {
            if (result > 0)
            {
                Triggered = true;

                throw new InvalidOperationException(
                    "Simulated renewal persistence failure.");
            }

            return base.SavedChangesAsync(
                eventData,
                result,
                cancellationToken);
        }
    }

    [Fact]
    public async Task RenewalPersistenceFailure_RollsBackChanges()
    {
        await WithSessionAsync(async (_, sessionId, token) =>
        {
            using var scope = _factory.Services.CreateScope();

            var context = VerifyDatabase(
                scope.ServiceProvider);

            var session = await context.UserSessions
                .SingleAsync(x => x.Id == sessionId);

            var now = DateTime.UtcNow;

            session.CreatedAtUtc = now.AddHours(-1);
            session.LastSeenAtUtc = now.AddMinutes(-10);
            session.IdleExpiresAtUtc = now.AddMinutes(20);

            await context.SaveChangesAsync();

            await context.Entry(session).ReloadAsync();

            var oldIdle = session.IdleExpiresAtUtc;
            var oldActivity = session.LastSeenAtUtc;
            var oldAbsolute = session.AbsoluteExpiresAtUtc;

            var interceptor = new RenewalFailureInterceptor();

            var options =
                new DbContextOptionsBuilder<StockGuardDbContext>()
                    .UseNpgsql(
                        context.Database.GetConnectionString())
                    .AddInterceptors(interceptor)
                    .Options;

            await using (var failingContext =
                new StockGuardDbContext(options))
            {
                Assert.Equal(
                    "stockguard_test",
                    failingContext.Database
                        .GetDbConnection().Database);

                var service = new SessionRenewalService(
                    failingContext,
                    new SessionTokenGenerator(),
                    Microsoft.Extensions.Options.Options.Create(
                        new StockGuard.Api.Services.Auth.SessionOptions()));

                var exception =
                    await Assert.ThrowsAsync<InvalidOperationException>(
                        () => service.RenewAsync(token));

                Assert.Equal(
                    "Simulated renewal persistence failure.",
                    exception.Message);

                Assert.True(interceptor.Triggered);
            }

            await context.Entry(session).ReloadAsync();

            Assert.Equal(
                oldIdle,
                session.IdleExpiresAtUtc);

            Assert.Equal(
                oldActivity,
                session.LastSeenAtUtc);

            Assert.Equal(
                oldAbsolute,
                session.AbsoluteExpiresAtUtc);

            Assert.True(
                (await ValidateAsync(token)).Succeeded);
        });
    }


    private async Task RevokeAsync(string? token)
    {
        using var scope = _factory.Services.CreateScope();

        VerifyDatabase(scope.ServiceProvider);

        var service = scope.ServiceProvider
            .GetRequiredService<SessionRevocationService>();

        await service.RevokeAsync(token);
    }

    [Fact]
    public void SessionRevocationService_CanBeResolved()
    {
        using var scope = _factory.Services.CreateScope();

        VerifyDatabase(scope.ServiceProvider);

        Assert.NotNull(
            scope.ServiceProvider
                .GetRequiredService<SessionRevocationService>());
    }

    [Fact]
    public async Task RevokedSession_CannotBeReused()
    {
        await WithSessionAsync(async (_, sessionId, token) =>
        {
            Assert.True(
                (await ValidateAsync(token)).Succeeded);

            await RevokeAsync(token);

            AssertRejected(await ValidateAsync(token));
            AssertRejected(await RenewAsync(token));

            using var scope = _factory.Services.CreateScope();

            var context = VerifyDatabase(
                scope.ServiceProvider);

            var session = await context.UserSessions
                .AsNoTracking()
                .SingleAsync(x => x.Id == sessionId);

            Assert.NotNull(session.RevokedAtUtc);

            Assert.True(
                session.RevokedAtUtc.Value >=
                session.CreatedAtUtc);
        });
    }

    [Fact]
    public async Task RepeatedRevocation_PreservesOriginalTimestamp()
    {
        await WithSessionAsync(async (_, sessionId, token) =>
        {
            await RevokeAsync(token);

            using var scope = _factory.Services.CreateScope();

            var context = VerifyDatabase(
                scope.ServiceProvider);

            var before = await context.UserSessions
                .AsNoTracking()
                .SingleAsync(x => x.Id == sessionId);

            Assert.NotNull(before.RevokedAtUtc);

            await Task.Delay(20);

            await RevokeAsync(token);
            await RevokeAsync(token);

            var after = await context.UserSessions
                .AsNoTracking()
                .SingleAsync(x => x.Id == sessionId);

            Assert.Equal(
                before.RevokedAtUtc,
                after.RevokedAtUtc);

            AssertRejected(await ValidateAsync(token));
        });
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("invalid-token")]
    [InlineData(" ")]
    public async Task MalformedToken_RevocationIsSafe(
        string? invalidToken)
    {
        await WithSessionAsync(async (_, sessionId, token) =>
        {
            await RevokeAsync(invalidToken);

            Assert.True(
                (await ValidateAsync(token)).Succeeded);

            using var scope = _factory.Services.CreateScope();

            var context = VerifyDatabase(
                scope.ServiceProvider);

            var session = await context.UserSessions
                .AsNoTracking()
                .SingleAsync(x => x.Id == sessionId);

            Assert.Null(session.RevokedAtUtc);
        });
    }

    [Fact]
    public async Task UnknownToken_DoesNotRevokeValidSession()
    {
        await WithSessionAsync(async (_, sessionId, token) =>
        {
            var generator = new SessionTokenGenerator();

            await RevokeAsync(generator.GenerateToken());

            Assert.True(
                (await ValidateAsync(token)).Succeeded);

            using var scope = _factory.Services.CreateScope();

            var context = VerifyDatabase(
                scope.ServiceProvider);

            var session = await context.UserSessions
                .AsNoTracking()
                .SingleAsync(x => x.Id == sessionId);

            Assert.Null(session.RevokedAtUtc);
        });
    }

    [Fact]
    public async Task TamperedToken_CannotRevokeValidSession()
    {
        await WithSessionAsync(async (_, sessionId, token) =>
        {
            var replacement = token[0] == 'A'
                ? 'B'
                : 'A';

            var tampered =
                replacement + token.Substring(1);

            await RevokeAsync(tampered);

            Assert.True(
                (await ValidateAsync(token)).Succeeded);

            using var scope = _factory.Services.CreateScope();

            var context = VerifyDatabase(
                scope.ServiceProvider);

            var session = await context.UserSessions
                .AsNoTracking()
                .SingleAsync(x => x.Id == sessionId);

            Assert.Null(session.RevokedAtUtc);
        });
    }

    [Fact]
    public async Task CancelledRevocation_PreservesSession()
    {
        await WithSessionAsync(async (_, sessionId, token) =>
        {
            using var scope = _factory.Services.CreateScope();

            var context = VerifyDatabase(
                scope.ServiceProvider);

            var service = scope.ServiceProvider
                .GetRequiredService<SessionRevocationService>();

            using var cancellation =
                new CancellationTokenSource();

            cancellation.Cancel();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(
                () => service.RevokeAsync(
                    token,
                    cancellation.Token));

            var session = await context.UserSessions
                .AsNoTracking()
                .SingleAsync(x => x.Id == sessionId);

            Assert.Null(session.RevokedAtUtc);

            Assert.True(
                (await ValidateAsync(token)).Succeeded);
        });
    }

    [Fact]
    public async Task Revocation_PreservesOtherSessionProperties()
    {
        await WithSessionAsync(async (_, sessionId, token) =>
        {
            using var scope = _factory.Services.CreateScope();

            var context = VerifyDatabase(
                scope.ServiceProvider);

            var before = await context.UserSessions
                .AsNoTracking()
                .SingleAsync(x => x.Id == sessionId);

            await RevokeAsync(token);

            var after = await context.UserSessions
                .AsNoTracking()
                .SingleAsync(x => x.Id == sessionId);

            Assert.Equal(before.Id, after.Id);
            Assert.Equal(before.UserId, after.UserId);
            Assert.Equal(before.TokenHash, after.TokenHash);
            Assert.Equal(before.SecurityStamp, after.SecurityStamp);
            Assert.Equal(before.CreatedAtUtc, after.CreatedAtUtc);
            Assert.Equal(before.LastSeenAtUtc, after.LastSeenAtUtc);
            Assert.Equal(before.IdleExpiresAtUtc, after.IdleExpiresAtUtc);
            Assert.Equal(before.AbsoluteExpiresAtUtc, after.AbsoluteExpiresAtUtc);
            Assert.Equal(before.RememberMe, after.RememberMe);

            Assert.NotNull(after.RevokedAtUtc);
        });
    }


    private async Task<int> RevokeAllForUserAsync(Guid userId)
    {
        using var scope = _factory.Services.CreateScope();

        VerifyDatabase(scope.ServiceProvider);

        var service = scope.ServiceProvider
            .GetRequiredService<SessionRevocationService>();

        var method = typeof(SessionRevocationService)
            .GetMethod(
                "RevokeAllAsync",
                System.Reflection.BindingFlags.Instance |
                System.Reflection.BindingFlags.NonPublic);

        Assert.NotNull(method);

        var operation = Assert.IsAssignableFrom<Task<int>>(
            method.Invoke(
                service,
                new object[]
                {
                    userId,
                    CancellationToken.None
                }));

        return await operation;
    }

    private async Task<string> CreateAdditionalSessionAsync(
        Guid userId)
    {
        using var scope = _factory.Services.CreateScope();

        var context = VerifyDatabase(
            scope.ServiceProvider);

        var user = await context.Users
            .AsNoTracking()
            .SingleAsync(x => x.Id == userId);

        var loginService = scope.ServiceProvider
            .GetRequiredService<LoginService>();

        var login = await loginService.VerifyCredentialsAsync(
            new LoginRequest
            {
                Email = user.Email!,
                Password = TestPassword
            });

        Assert.True(login.Succeeded);

        using var sessionScope =
            _factory.Services.CreateScope();

        VerifyDatabase(sessionScope.ServiceProvider);

        var creationService = sessionScope.ServiceProvider
            .GetRequiredService<SessionCreationService>();

        var result = await creationService.CreateAsync(
            login,
            true);

        Assert.True(result.Succeeded);

        var property = typeof(SessionCreationResult)
            .GetProperty(
                "Token",
                System.Reflection.BindingFlags.Instance |
                System.Reflection.BindingFlags.NonPublic);

        Assert.NotNull(property);

        return Assert.IsType<string>(
            property.GetValue(result));
    }

    [Fact]
    public async Task BulkRevocation_RevokesAllUserSessions()
    {
        await WithSessionAsync(async (userId, _, token) =>
        {
            var secondToken =
                await CreateAdditionalSessionAsync(userId);

            var thirdToken =
                await CreateAdditionalSessionAsync(userId);

            Assert.True(
                (await ValidateAsync(token)).Succeeded);

            Assert.True(
                (await ValidateAsync(secondToken)).Succeeded);

            Assert.True(
                (await ValidateAsync(thirdToken)).Succeeded);

            var affected =
                await RevokeAllForUserAsync(userId);

            Assert.Equal(3, affected);

            foreach (var sessionToken in new[]
            {
                token,
                secondToken,
                thirdToken
            })
            {
                AssertRejected(
                    await ValidateAsync(sessionToken));

                AssertRejected(
                    await RenewAsync(sessionToken));
            }

            using var scope =
                _factory.Services.CreateScope();

            var context = VerifyDatabase(
                scope.ServiceProvider);

            var sessions = await context.UserSessions
                .AsNoTracking()
                .Where(x => x.UserId == userId)
                .ToListAsync();

            Assert.Equal(3, sessions.Count);

            Assert.All(sessions, session =>
            {
                Assert.NotNull(session.RevokedAtUtc);
            });
        });
    }

    [Fact]
    public async Task BulkRevocation_DoesNotAffectOtherUsers()
    {
        await WithSessionAsync(async (firstUserId, _, firstToken) =>
        {
            await WithSessionAsync(async (secondUserId, _, secondToken) =>
            {
                Assert.NotEqual(
                    firstUserId,
                    secondUserId);

                Assert.True(
                    (await ValidateAsync(firstToken)).Succeeded);

                Assert.True(
                    (await ValidateAsync(secondToken)).Succeeded);

                Assert.Equal(
                    1,
                    await RevokeAllForUserAsync(firstUserId));

                AssertRejected(
                    await ValidateAsync(firstToken));

                Assert.True(
                    (await ValidateAsync(secondToken)).Succeeded);

                Assert.True(
                    (await RenewAsync(secondToken)).Succeeded);
            });
        });
    }

    [Fact]
    public async Task BulkRevocation_PreservesExistingRevocation()
    {
        await WithSessionAsync(async (userId, sessionId, token) =>
        {
            var secondToken =
                await CreateAdditionalSessionAsync(userId);

            await RevokeAsync(token);

            using var scope =
                _factory.Services.CreateScope();

            var context = VerifyDatabase(
                scope.ServiceProvider);

            var before = await context.UserSessions
                .AsNoTracking()
                .SingleAsync(x => x.Id == sessionId);

            Assert.NotNull(before.RevokedAtUtc);

            Assert.Equal(
                1,
                await RevokeAllForUserAsync(userId));

            var after = await context.UserSessions
                .AsNoTracking()
                .SingleAsync(x => x.Id == sessionId);

            Assert.Equal(
                before.RevokedAtUtc,
                after.RevokedAtUtc);

            AssertRejected(
                await ValidateAsync(secondToken));

            Assert.Equal(
                0,
                await RevokeAllForUserAsync(userId));
        });
    }

    [Fact]
    public async Task IndividualRevocation_PreservesOtherDevices()
    {
        await WithSessionAsync(async (userId, _, token) =>
        {
            var secondToken =
                await CreateAdditionalSessionAsync(userId);

            await RevokeAsync(token);

            AssertRejected(await ValidateAsync(token));

            Assert.True(
                (await ValidateAsync(secondToken)).Succeeded);

            Assert.True(
                (await RenewAsync(secondToken)).Succeeded);
        });
    }

    [Fact]
    public async Task BulkRevocation_UnknownUserIsSafe()
    {
        await WithSessionAsync(async (_, _, token) =>
        {
            Assert.Equal(
                0,
                await RevokeAllForUserAsync(Guid.NewGuid()));

            Assert.Equal(
                0,
                await RevokeAllForUserAsync(Guid.Empty));

            Assert.True(
                (await ValidateAsync(token)).Succeeded);
        });
    }

    [Fact]
    public async Task BulkRevocation_AllowsSubsequentValidLogin()
    {
        await WithSessionAsync(async (userId, _, token) =>
        {
            Assert.Equal(
                1,
                await RevokeAllForUserAsync(userId));

            AssertRejected(await ValidateAsync(token));

            var newToken =
                await CreateAdditionalSessionAsync(userId);

            Assert.NotEqual(token, newToken);

            Assert.True(
                (await ValidateAsync(newToken)).Succeeded);

            AssertRejected(await ValidateAsync(token));
        });
    }


    [Fact]
    public async Task ConcurrentRevocations_PreserveSessionIntegrity()
    {
        await WithSessionAsync(async (_, sessionId, token) =>
        {
            var requests = Enumerable.Range(0, 10)
                .Select(_ => RevokeAsync(token))
                .ToArray();

            await Task.WhenAll(requests);

            AssertRejected(await ValidateAsync(token));
            AssertRejected(await RenewAsync(token));

            using var scope = _factory.Services.CreateScope();

            var context = VerifyDatabase(
                scope.ServiceProvider);

            var session = await context.UserSessions
                .AsNoTracking()
                .SingleAsync(x => x.Id == sessionId);

            Assert.NotNull(session.RevokedAtUtc);

            Assert.True(
                session.RevokedAtUtc.Value >=
                session.CreatedAtUtc);

            var originalRevocation =
                session.RevokedAtUtc;

            await RevokeAsync(token);

            var after = await context.UserSessions
                .AsNoTracking()
                .SingleAsync(x => x.Id == sessionId);

            Assert.Equal(
                originalRevocation,
                after.RevokedAtUtc);
        });
    }

    [Fact]
    public async Task ConcurrentRenewalAndRevocation_CannotRestoreSession()
    {
        await WithSessionAsync(async (_, sessionId, token) =>
        {
            using var scope = _factory.Services.CreateScope();

            var context = VerifyDatabase(
                scope.ServiceProvider);

            var session = await context.UserSessions
                .SingleAsync(x => x.Id == sessionId);

            var now = DateTime.UtcNow;

            session.CreatedAtUtc = now.AddHours(-1);
            session.LastSeenAtUtc = now.AddMinutes(-10);
            session.IdleExpiresAtUtc = now.AddMinutes(20);

            await context.SaveChangesAsync();

            var operations = new List<Task>();

            for (var i = 0; i < 5; i++)
            {
                operations.Add(RenewAsync(token));
                operations.Add(RevokeAsync(token));
            }

            await Task.WhenAll(operations);

            await context.Entry(session).ReloadAsync();

            Assert.NotNull(session.RevokedAtUtc);

            AssertRejected(await ValidateAsync(token));
            AssertRejected(await RenewAsync(token));

            var originalRevocation =
                session.RevokedAtUtc;

            await context.Entry(session).ReloadAsync();

            Assert.Equal(
                originalRevocation,
                session.RevokedAtUtc);
        });
    }

    [Fact]
    public async Task ConcurrentBulkRevocations_RevokeEachSessionOnce()
    {
        await WithSessionAsync(async (userId, _, token) =>
        {
            var secondToken =
                await CreateAdditionalSessionAsync(userId);

            var thirdToken =
                await CreateAdditionalSessionAsync(userId);

            var operations = Enumerable.Range(0, 5)
                .Select(_ => RevokeAllForUserAsync(userId))
                .ToArray();

            var results = await Task.WhenAll(operations);

            Assert.Equal(3, results.Sum());

            AssertRejected(await ValidateAsync(token));
            AssertRejected(await ValidateAsync(secondToken));
            AssertRejected(await ValidateAsync(thirdToken));

            Assert.Equal(
                0,
                await RevokeAllForUserAsync(userId));
        });
    }

    private sealed class RevocationFailureInterceptor :
        Microsoft.EntityFrameworkCore.Diagnostics.DbCommandInterceptor
    {
        public bool Triggered { get; private set; }

        public override ValueTask<int> NonQueryExecutedAsync(
            System.Data.Common.DbCommand command,
            Microsoft.EntityFrameworkCore.Diagnostics.CommandExecutedEventData eventData,
            int result,
            CancellationToken cancellationToken = default)
        {
            if (result > 0 &&
                command.CommandText.TrimStart().StartsWith(
                    "UPDATE",
                    StringComparison.OrdinalIgnoreCase) &&
                command.CommandText.Contains(
                    "user_sessions",
                    StringComparison.OrdinalIgnoreCase) &&
                command.CommandText.Contains(
                    "RevokedAtUtc",
                    StringComparison.Ordinal))
            {
                Triggered = true;

                throw new InvalidOperationException(
                    "Simulated revocation persistence failure.");
            }

            return base.NonQueryExecutedAsync(
                command,
                eventData,
                result,
                cancellationToken);
        }
    }


    [Fact]
    public async Task RevocationPersistenceFailure_RollsBackChanges()
    {
        await WithSessionAsync(async (_, sessionId, token) =>
        {
            using var scope = _factory.Services.CreateScope();

            var context = VerifyDatabase(
                scope.ServiceProvider);

            var before = await context.UserSessions
                .AsNoTracking()
                .SingleAsync(x => x.Id == sessionId);

            Assert.Null(before.RevokedAtUtc);

            var interceptor =
                new RevocationFailureInterceptor();

            var options =
                new DbContextOptionsBuilder<StockGuardDbContext>()
                    .UseNpgsql(
                        context.Database.GetConnectionString())
                    .AddInterceptors(interceptor)
                    .Options;

            await using (var failingContext =
                new StockGuardDbContext(options))
            {
                Assert.Equal(
                    "stockguard_test",
                    failingContext.Database
                        .GetDbConnection().Database);

                var service = new SessionRevocationService(
                    failingContext,
                    new SessionTokenGenerator());

                var exception =
                    await Assert.ThrowsAsync<InvalidOperationException>(
                        () => service.RevokeAsync(token));

                Assert.Equal(
                    "Simulated revocation persistence failure.",
                    exception.Message);

                Assert.True(interceptor.Triggered);
            }

            var after = await context.UserSessions
                .AsNoTracking()
                .SingleAsync(x => x.Id == sessionId);

            Assert.Null(after.RevokedAtUtc);

            Assert.Equal(
                before.TokenHash,
                after.TokenHash);

            Assert.Equal(
                before.LastSeenAtUtc,
                after.LastSeenAtUtc);

            Assert.Equal(
                before.IdleExpiresAtUtc,
                after.IdleExpiresAtUtc);

            Assert.Equal(
                before.AbsoluteExpiresAtUtc,
                after.AbsoluteExpiresAtUtc);

            Assert.True(
                (await ValidateAsync(token)).Succeeded);

            await RevokeAsync(token);

            AssertRejected(await ValidateAsync(token));
        });
    }


    [Fact]
    public async Task Revocation_DoesNotPersistUnrelatedChanges()
    {
        await WithSessionAsync(async (_, sessionId, token) =>
        {
            await WithSessionAsync(async (otherUserId, _, otherToken) =>
            {
                using var scope =
                    _factory.Services.CreateScope();

                var context = VerifyDatabase(
                    scope.ServiceProvider);

                var otherUser = await context.Users
                    .SingleAsync(x => x.Id == otherUserId);

                var originalName = otherUser.FirstName;

                otherUser.FirstName = "Uncommitted change";

                context.ChangeTracker.DetectChanges();

                Assert.Equal(
                    EntityState.Modified,
                    context.Entry(otherUser).State);

                var service = scope.ServiceProvider
                    .GetRequiredService<SessionRevocationService>();

                await service.RevokeAsync(token);

                using var verificationScope =
                    _factory.Services.CreateScope();

                var verificationContext = VerifyDatabase(
                    verificationScope.ServiceProvider);

                var persistedUser =
                    await verificationContext.Users
                        .AsNoTracking()
                        .SingleAsync(x => x.Id == otherUserId);

                Assert.Equal(
                    originalName,
                    persistedUser.FirstName);

                var revokedSession =
                    await verificationContext.UserSessions
                        .AsNoTracking()
                        .SingleAsync(x => x.Id == sessionId);

                Assert.NotNull(
                    revokedSession.RevokedAtUtc);

                Assert.Equal(
                    EntityState.Modified,
                    context.Entry(otherUser).State);

                AssertRejected(
                    await ValidateAsync(token));

                Assert.True(
                    (await ValidateAsync(otherToken)).Succeeded);
            });
        });
    }

    [Fact]
    public async Task BulkRevocationPersistenceFailure_RollsBackAllSessions()
    {
        await WithSessionAsync(async (userId, _, token) =>
        {
            var secondToken =
                await CreateAdditionalSessionAsync(userId);

            using var scope =
                _factory.Services.CreateScope();

            var context = VerifyDatabase(
                scope.ServiceProvider);

            var interceptor =
                new RevocationFailureInterceptor();

            var options =
                new DbContextOptionsBuilder<StockGuardDbContext>()
                    .UseNpgsql(
                        context.Database.GetConnectionString())
                    .AddInterceptors(interceptor)
                    .Options;

            await using (var failingContext =
                new StockGuardDbContext(options))
            {
                Assert.Equal(
                    "stockguard_test",
                    failingContext.Database
                        .GetDbConnection().Database);

                var service = new SessionRevocationService(
                    failingContext,
                    new SessionTokenGenerator());

                var method = typeof(SessionRevocationService)
                    .GetMethod(
                        "RevokeAllAsync",
                        System.Reflection.BindingFlags.Instance |
                        System.Reflection.BindingFlags.NonPublic);

                Assert.NotNull(method);

                var exception =
                    await Assert.ThrowsAsync<InvalidOperationException>(
                        async () =>
                        {
                            var operation =
                                Assert.IsAssignableFrom<Task<int>>(
                                    method.Invoke(
                                        service,
                                        new object[]
                                        {
                                            userId,
                                            CancellationToken.None
                                        }));

                            await operation;
                        });

                Assert.Equal(
                    "Simulated revocation persistence failure.",
                    exception.Message);

                Assert.True(interceptor.Triggered);
            }

            var sessions = await context.UserSessions
                .AsNoTracking()
                .Where(x => x.UserId == userId)
                .ToListAsync();

            Assert.Equal(2, sessions.Count);

            Assert.All(sessions, session =>
            {
                Assert.Null(session.RevokedAtUtc);
            });

            Assert.True(
                (await ValidateAsync(token)).Succeeded);

            Assert.True(
                (await ValidateAsync(secondToken)).Succeeded);

            Assert.Equal(
                2,
                await RevokeAllForUserAsync(userId));

            AssertRejected(await ValidateAsync(token));
            AssertRejected(await ValidateAsync(secondToken));
        });
    }


    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SessionOperations_RejectPendingDatabaseChanges(
        bool createSession)
    {
        await WithSessionAsync(async (userId, sessionId, token) =>
        {
            using var loginScope =
                _factory.Services.CreateScope();

            var loginContext = VerifyDatabase(
                loginScope.ServiceProvider);

            var account = await loginContext.Users
                .AsNoTracking()
                .SingleAsync(x => x.Id == userId);

            var loginService = loginScope.ServiceProvider
                .GetRequiredService<LoginService>();

            var login = await loginService.VerifyCredentialsAsync(
                new LoginRequest
                {
                    Email = account.Email!,
                    Password = TestPassword
                });

            Assert.True(login.Succeeded);

            using var scope =
                _factory.Services.CreateScope();

            var context = VerifyDatabase(
                scope.ServiceProvider);

            var user = await context.Users
                .SingleAsync(x => x.Id == userId);

            var originalName = user.FirstName;

            var originalSession = await context.UserSessions
                .AsNoTracking()
                .SingleAsync(x => x.Id == sessionId);

            var originalCount = await context.UserSessions
                .CountAsync(x => x.UserId == userId);

            user.FirstName = "Pending unsaved change";

            context.ChangeTracker.DetectChanges();

            Assert.True(context.ChangeTracker.HasChanges());

            var exception =
                await Assert.ThrowsAsync<InvalidOperationException>(
                    async () =>
                    {
                        if (createSession)
                        {
                            var service = scope.ServiceProvider
                                .GetRequiredService<SessionCreationService>();

                            await service.CreateAsync(login, false);
                        }
                        else
                        {
                            var service = scope.ServiceProvider
                                .GetRequiredService<SessionRenewalService>();

                            await service.RenewAsync(token);
                        }
                    });

            Assert.Equal(
                "Session operations require a clean database context.",
                exception.Message);

            Assert.Equal(
                EntityState.Modified,
                context.Entry(user).State);

            Assert.Equal(
                "Pending unsaved change",
                user.FirstName);

            using var verificationScope =
                _factory.Services.CreateScope();

            var verificationContext = VerifyDatabase(
                verificationScope.ServiceProvider);

            var persistedUser = await verificationContext.Users
                .AsNoTracking()
                .SingleAsync(x => x.Id == userId);

            Assert.Equal(
                originalName,
                persistedUser.FirstName);

            var persistedSession =
                await verificationContext.UserSessions
                    .AsNoTracking()
                    .SingleAsync(x => x.Id == sessionId);

            Assert.Equal(
                originalSession.LastSeenAtUtc,
                persistedSession.LastSeenAtUtc);

            Assert.Equal(
                originalSession.IdleExpiresAtUtc,
                persistedSession.IdleExpiresAtUtc);

            Assert.Equal(
                originalSession.AbsoluteExpiresAtUtc,
                persistedSession.AbsoluteExpiresAtUtc);

            Assert.Equal(
                originalSession.TokenHash,
                persistedSession.TokenHash);

            Assert.Equal(
                originalSession.RevokedAtUtc,
                persistedSession.RevokedAtUtc);

            Assert.Equal(
                originalCount,
                await verificationContext.UserSessions
                    .CountAsync(x => x.UserId == userId));

            Assert.True(
                (await ValidateAsync(token)).Succeeded);

            context.Entry(user).State =
                EntityState.Unchanged;

            await context.Entry(user).ReloadAsync();

            Assert.False(context.ChangeTracker.HasChanges());

            if (createSession)
            {
                var service = scope.ServiceProvider
                    .GetRequiredService<SessionCreationService>();

                var result = await service.CreateAsync(
                    login,
                    false);

                Assert.True(result.Succeeded);
            }
            else
            {
                var service = scope.ServiceProvider
                    .GetRequiredService<SessionRenewalService>();

                var result = await service.RenewAsync(token);

                Assert.True(result.Succeeded);
            }
        });
    }


    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SessionOperations_RespectDatabaseAccountLock(
        bool revokeSession)
    {
        await WithSessionAsync(async (userId, sessionId, token) =>
        {
            using var lockScope =
                _factory.Services.CreateScope();

            var lockContext = VerifyDatabase(
                lockScope.ServiceProvider);

            var originalSession = await lockContext.UserSessions
                .AsNoTracking()
                .SingleAsync(x => x.Id == sessionId);

            using var timeout = new CancellationTokenSource(
                TimeSpan.FromSeconds(20));

            await using var transaction =
                await lockContext.Database.BeginTransactionAsync(
                    timeout.Token);

            var lockedUsers = await lockContext.Users
                .FromSqlInterpolated(
                    $"""
                    SELECT *
                    FROM users
                    WHERE "Id" = {userId}
                    FOR UPDATE
                    """)
                .AsNoTracking()
                .ToListAsync(timeout.Token);

            Assert.Single(lockedUsers);

            using var operationScope =
                _factory.Services.CreateScope();

            var operationContext = VerifyDatabase(
                operationScope.ServiceProvider);

            await operationContext.Database
                .OpenConnectionAsync(timeout.Token);

            try
            {
                await operationContext.Database.ExecuteSqlRawAsync(
                    "SET lock_timeout = '1000ms'",
                    timeout.Token);

                var exception =
                    await Assert.ThrowsAsync<InvalidOperationException>(
                        async () =>
                        {
                            if (revokeSession)
                            {
                                var service = operationScope.ServiceProvider
                                    .GetRequiredService<SessionRevocationService>();

                                await service.RevokeAsync(
                                    token,
                                    timeout.Token);
                            }
                            else
                            {
                                var service = operationScope.ServiceProvider
                                    .GetRequiredService<SessionRenewalService>();

                                await service.RenewAsync(
                                    token,
                                    timeout.Token);
                            }
                        });

                var postgresException =
                    Assert.IsType<Npgsql.PostgresException>(
                        exception.InnerException);

                Assert.Equal("55P03", postgresException.SqlState);
            }
            finally
            {
                try
                {
                    await operationContext.Database.ExecuteSqlRawAsync(
                        "RESET lock_timeout",
                        CancellationToken.None);
                }
                finally
                {
                    await operationContext.Database
                        .CloseConnectionAsync();
                }
            }

            await transaction.RollbackAsync(timeout.Token);

            using var verificationScope =
                _factory.Services.CreateScope();

            var verificationContext = VerifyDatabase(
                verificationScope.ServiceProvider);

            var persistedSession =
                await verificationContext.UserSessions
                    .AsNoTracking()
                    .SingleAsync(x => x.Id == sessionId);

            Assert.Equal(
                originalSession.RevokedAtUtc,
                persistedSession.RevokedAtUtc);

            Assert.Equal(
                originalSession.LastSeenAtUtc,
                persistedSession.LastSeenAtUtc);

            Assert.Equal(
                originalSession.IdleExpiresAtUtc,
                persistedSession.IdleExpiresAtUtc);

            Assert.Equal(
                originalSession.AbsoluteExpiresAtUtc,
                persistedSession.AbsoluteExpiresAtUtc);

            Assert.Equal(
                originalSession.TokenHash,
                persistedSession.TokenHash);

            Assert.True(
                (await ValidateAsync(token)).Succeeded);

            if (revokeSession)
            {
                await RevokeAsync(token);

                AssertRejected(
                    await ValidateAsync(token));
            }
            else
            {
                Assert.True(
                    (await RenewAsync(token)).Succeeded);
            }
        });
    }


    private sealed class CancelBeforeSessionCommitInterceptor :
        Microsoft.EntityFrameworkCore.Diagnostics.DbTransactionInterceptor
    {
        private readonly CancellationTokenSource _cancellation;

        public bool Triggered { get; private set; }

        public CancelBeforeSessionCommitInterceptor(
            CancellationTokenSource cancellation)
        {
            _cancellation = cancellation;
        }

        public override ValueTask<
            Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult>
            TransactionCommittingAsync(
                System.Data.Common.DbTransaction transaction,
                Microsoft.EntityFrameworkCore.Diagnostics.TransactionEventData eventData,
                Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult result,
                CancellationToken cancellationToken = default)
        {
            Triggered = true;

            _cancellation.Cancel();

            cancellationToken.ThrowIfCancellationRequested();

            throw new OperationCanceledException(
                _cancellation.Token);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SessionCancellationBeforeCommit_RollsBackChanges(
        bool revokeSession)
    {
        await WithSessionAsync(async (_, sessionId, token) =>
        {
            using var scope =
                _factory.Services.CreateScope();

            var context = VerifyDatabase(
                scope.ServiceProvider);

            var session = await context.UserSessions
                .SingleAsync(x => x.Id == sessionId);

            var now = DateTime.UtcNow;

            session.CreatedAtUtc = now.AddHours(-1);
            session.LastSeenAtUtc = now.AddMinutes(-10);
            session.IdleExpiresAtUtc = now.AddMinutes(20);

            await context.SaveChangesAsync();

            await context.Entry(session).ReloadAsync();

            var originalActivity = session.LastSeenAtUtc;
            var originalIdle = session.IdleExpiresAtUtc;
            var originalAbsolute = session.AbsoluteExpiresAtUtc;
            var originalHash = session.TokenHash;

            Assert.Null(session.RevokedAtUtc);

            using var cancellation =
                new CancellationTokenSource();

            var interceptor =
                new CancelBeforeSessionCommitInterceptor(
                    cancellation);

            var options =
                new DbContextOptionsBuilder<StockGuardDbContext>()
                    .UseNpgsql(
                        context.Database.GetConnectionString())
                    .AddInterceptors(interceptor)
                    .Options;

            await using (var operationContext =
                new StockGuardDbContext(options))
            {
                Assert.Equal(
                    "stockguard_test",
                    operationContext.Database
                        .GetDbConnection().Database);

                await Assert.ThrowsAnyAsync<OperationCanceledException>(
                    async () =>
                    {
                        if (revokeSession)
                        {
                            var service =
                                new SessionRevocationService(
                                    operationContext,
                                    new SessionTokenGenerator());

                            await service.RevokeAsync(
                                token,
                                cancellation.Token);
                        }
                        else
                        {
                            var service =
                                new SessionRenewalService(
                                    operationContext,
                                    new SessionTokenGenerator(),
                                    Microsoft.Extensions.Options.Options.Create(
                                        new SessionOptions()));

                            await service.RenewAsync(
                                token,
                                cancellation.Token);
                        }
                    });

                Assert.True(interceptor.Triggered);

                Assert.True(
                    cancellation.IsCancellationRequested);
            }

            await context.Entry(session).ReloadAsync();

            Assert.Equal(
                originalActivity,
                session.LastSeenAtUtc);

            Assert.Equal(
                originalIdle,
                session.IdleExpiresAtUtc);

            Assert.Equal(
                originalAbsolute,
                session.AbsoluteExpiresAtUtc);

            Assert.Equal(
                originalHash,
                session.TokenHash);

            Assert.Null(session.RevokedAtUtc);

            Assert.True(
                (await ValidateAsync(token)).Succeeded);

            if (revokeSession)
            {
                await RevokeAsync(token);

                AssertRejected(
                    await ValidateAsync(token));
            }
            else
            {
                Assert.True(
                    (await RenewAsync(token)).Succeeded);

                await context.Entry(session).ReloadAsync();

                Assert.True(
                    session.LastSeenAtUtc > originalActivity);
            }
        });
    }


    private sealed class AccountLockCancellationInterceptor :
        Microsoft.EntityFrameworkCore.Diagnostics.DbCommandInterceptor
    {
        private readonly CancellationTokenSource _cancellation;

        public bool Triggered { get; private set; }

        public AccountLockCancellationInterceptor(
            CancellationTokenSource cancellation)
        {
            _cancellation = cancellation;
        }

        public override ValueTask<
            Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<
                System.Data.Common.DbDataReader>>
            ReaderExecutingAsync(
                System.Data.Common.DbCommand command,
                Microsoft.EntityFrameworkCore.Diagnostics.CommandEventData eventData,
                Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<
                    System.Data.Common.DbDataReader> result,
                CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains(
                    "FOR UPDATE",
                    StringComparison.OrdinalIgnoreCase) &&
                command.CommandText.Contains(
                    "FROM users",
                    StringComparison.OrdinalIgnoreCase))
            {
                Triggered = true;

                _cancellation.CancelAfter(
                    TimeSpan.FromMilliseconds(500));
            }

            return base.ReaderExecutingAsync(
                command,
                eventData,
                result,
                cancellationToken);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SessionOperations_CancelWhileAccountLocked(
        bool revokeSession)
    {
        await WithSessionAsync(async (userId, sessionId, token) =>
        {
            using var lockScope =
                _factory.Services.CreateScope();

            var lockContext = VerifyDatabase(
                lockScope.ServiceProvider);

            var originalSession = await lockContext.UserSessions
                .AsNoTracking()
                .SingleAsync(x => x.Id == sessionId);

            using var deadline =
                new CancellationTokenSource(
                    TimeSpan.FromSeconds(20));

            await using var transaction =
                await lockContext.Database.BeginTransactionAsync(
                    deadline.Token);

            var lockedUsers = await lockContext.Users
                .FromSqlInterpolated(
                    $"""
                    SELECT *
                    FROM users
                    WHERE "Id" = {userId}
                    FOR UPDATE
                    """)
                .AsNoTracking()
                .ToListAsync(deadline.Token);

            Assert.Single(lockedUsers);

            using var cancellation =
                CancellationTokenSource.CreateLinkedTokenSource(
                    deadline.Token);

            var interceptor =
                new AccountLockCancellationInterceptor(
                    cancellation);

            var options =
                new DbContextOptionsBuilder<StockGuardDbContext>()
                    .UseNpgsql(
                        lockContext.Database.GetConnectionString())
                    .AddInterceptors(interceptor)
                    .Options;

            await using (var operationContext =
                new StockGuardDbContext(options))
            {
                Assert.Equal(
                    "stockguard_test",
                    operationContext.Database
                        .GetDbConnection().Database);

                await Assert.ThrowsAnyAsync<OperationCanceledException>(
                    async () =>
                    {
                        if (revokeSession)
                        {
                            var service =
                                new SessionRevocationService(
                                    operationContext,
                                    new SessionTokenGenerator());

                            await service.RevokeAsync(
                                token,
                                cancellation.Token);
                        }
                        else
                        {
                            var service =
                                new SessionRenewalService(
                                    operationContext,
                                    new SessionTokenGenerator(),
                                    Microsoft.Extensions.Options.Options.Create(
                                        new SessionOptions()));

                            await service.RenewAsync(
                                token,
                                cancellation.Token);
                        }
                    });

                Assert.True(interceptor.Triggered);

                Assert.True(
                    cancellation.IsCancellationRequested);

                Assert.False(
                    deadline.IsCancellationRequested);
            }

            await transaction.RollbackAsync(
                deadline.Token);

            using var verificationScope =
                _factory.Services.CreateScope();

            var verificationContext = VerifyDatabase(
                verificationScope.ServiceProvider);

            var persistedSession =
                await verificationContext.UserSessions
                    .AsNoTracking()
                    .SingleAsync(x => x.Id == sessionId);

            Assert.Equal(
                originalSession.RevokedAtUtc,
                persistedSession.RevokedAtUtc);

            Assert.Equal(
                originalSession.LastSeenAtUtc,
                persistedSession.LastSeenAtUtc);

            Assert.Equal(
                originalSession.IdleExpiresAtUtc,
                persistedSession.IdleExpiresAtUtc);

            Assert.Equal(
                originalSession.AbsoluteExpiresAtUtc,
                persistedSession.AbsoluteExpiresAtUtc);

            Assert.Equal(
                originalSession.TokenHash,
                persistedSession.TokenHash);

            Assert.True(
                (await ValidateAsync(token)).Succeeded);

            if (revokeSession)
            {
                await RevokeAsync(token);

                AssertRejected(
                    await ValidateAsync(token));
            }
            else
            {
                Assert.True(
                    (await RenewAsync(token)).Succeeded);
            }
        });
    }


    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CredentialVerification_RejectsPendingChanges(
        bool validPassword)
    {
        await WithSessionAsync(async (userId, sessionId, token) =>
        {
            using var scope =
                _factory.Services.CreateScope();

            var context = VerifyDatabase(
                scope.ServiceProvider);

            var user = await context.Users
                .SingleAsync(x => x.Id == userId);

            var originalName = user.FirstName;
            var originalFailedCount = user.AccessFailedCount;
            var originalLockoutEnd = user.LockoutEnd;

            user.FirstName = "Pending credential test change";

            context.ChangeTracker.DetectChanges();

            Assert.Equal(
                EntityState.Modified,
                context.Entry(user).State);

            var service = scope.ServiceProvider
                .GetRequiredService<LoginService>();

            var request = new LoginRequest
            {
                Email = user.Email!,
                Password = validPassword
                    ? TestPassword
                    : "incorrect test password"
            };

            var exception =
                await Assert.ThrowsAsync<InvalidOperationException>(
                    () => service.VerifyCredentialsAsync(request));

            Assert.Equal(
                "Credential verification requires a clean database context.",
                exception.Message);

            Assert.Equal(
                "Pending credential test change",
                user.FirstName);

            Assert.Equal(
                EntityState.Modified,
                context.Entry(user).State);

            using var verificationScope =
                _factory.Services.CreateScope();

            var verificationContext = VerifyDatabase(
                verificationScope.ServiceProvider);

            var persistedUser = await verificationContext.Users
                .AsNoTracking()
                .SingleAsync(x => x.Id == userId);

            Assert.Equal(
                originalName,
                persistedUser.FirstName);

            Assert.Equal(
                originalFailedCount,
                persistedUser.AccessFailedCount);

            Assert.Equal(
                originalLockoutEnd,
                persistedUser.LockoutEnd);

            Assert.True(
                (await ValidateAsync(token)).Succeeded);

            await context.Entry(user).ReloadAsync();

            Assert.False(
                context.ChangeTracker.HasChanges());

            var retry =
                await service.VerifyCredentialsAsync(request);

            Assert.Equal(
                validPassword,
                retry.Succeeded);
        });
    }


    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task Revocation_RejectsTrackedTargetSessions(
        bool bulkRevocation,
        bool modifySession)
    {
        await WithSessionAsync(async (userId, sessionId, token) =>
        {
            using var scope =
                _factory.Services.CreateScope();

            var context = VerifyDatabase(
                scope.ServiceProvider);

            var session = await context.UserSessions
                .SingleAsync(x => x.Id == sessionId);

            var originalIdle = session.IdleExpiresAtUtc;
            var originalLastSeen = session.LastSeenAtUtc;
            var originalHash = session.TokenHash;

            Assert.Null(session.RevokedAtUtc);

            if (modifySession)
            {
                session.IdleExpiresAtUtc =
                    originalIdle.AddMinutes(-1);
            }

            context.ChangeTracker.DetectChanges();

            var expectedState = modifySession
                ? EntityState.Modified
                : EntityState.Unchanged;

            var expectedIdle = session.IdleExpiresAtUtc;

            Assert.Equal(
                expectedState,
                context.Entry(session).State);

            var service = scope.ServiceProvider
                .GetRequiredService<SessionRevocationService>();

            var exception =
                await Assert.ThrowsAsync<InvalidOperationException>(
                    async () =>
                    {
                        if (bulkRevocation)
                        {
                            var method =
                                typeof(SessionRevocationService)
                                    .GetMethod(
                                        "RevokeAllAsync",
                                        System.Reflection.BindingFlags.Instance |
                                        System.Reflection.BindingFlags.NonPublic);

                            Assert.NotNull(method);

                            var operation =
                                Assert.IsAssignableFrom<Task<int>>(
                                    method.Invoke(
                                        service,
                                        new object[]
                                        {
                                            userId,
                                            CancellationToken.None
                                        }));

                            await operation;
                        }
                        else
                        {
                            await service.RevokeAsync(token);
                        }
                    });

            Assert.Equal(
                "Session revocation requires untracked target sessions.",
                exception.Message);

            Assert.Equal(
                expectedState,
                context.Entry(session).State);

            Assert.Equal(
                expectedIdle,
                session.IdleExpiresAtUtc);

            using var verificationScope =
                _factory.Services.CreateScope();

            var verificationContext = VerifyDatabase(
                verificationScope.ServiceProvider);

            var persisted = await verificationContext.UserSessions
                .AsNoTracking()
                .SingleAsync(x => x.Id == sessionId);

            Assert.Null(persisted.RevokedAtUtc);
            Assert.Equal(originalIdle, persisted.IdleExpiresAtUtc);
            Assert.Equal(originalLastSeen, persisted.LastSeenAtUtc);
            Assert.Equal(originalHash, persisted.TokenHash);

            Assert.True(
                (await ValidateAsync(token)).Succeeded);

            context.Entry(session).State =
                EntityState.Detached;

            if (bulkRevocation)
            {
                Assert.Equal(
                    1,
                    await RevokeAllForUserAsync(userId));
            }
            else
            {
                await service.RevokeAsync(token);
            }

            AssertRejected(await ValidateAsync(token));
        });
    }


    private async Task<Microsoft.AspNetCore.Authentication.AuthenticateResult>
        AuthenticateSessionAsync(
            string token,
            bool https = true)
    {
        using var scope =
            _factory.Services.CreateScope();

        VerifyDatabase(scope.ServiceProvider);

        var context =
            new Microsoft.AspNetCore.Http.DefaultHttpContext
            {
                RequestServices = scope.ServiceProvider
            };

        context.Request.Scheme =
            https ? "https" : "http";

        context.Request.Headers["Cookie"] =
            $"{SessionCookieService.CookieName}={token}";

        var authentication = scope.ServiceProvider
            .GetRequiredService<
                Microsoft.AspNetCore.Authentication.IAuthenticationService>();

        return await authentication.AuthenticateAsync(
            context,
            SessionAuthenticationHandler.SchemeName);
    }

    [Fact]
    public async Task AuthenticationHandler_ValidSession()
    {
        await WithSessionAsync(async (userId, sessionId, token) =>
        {
            var result = await AuthenticateSessionAsync(token);

            Assert.True(result.Succeeded);
            Assert.NotNull(result.Principal);
            Assert.NotNull(result.Principal.Identity);
            Assert.True(result.Principal.Identity.IsAuthenticated);

            Assert.Equal(
                SessionAuthenticationHandler.SchemeName,
                result.Principal.Identity.AuthenticationType);

            Assert.Equal(
                userId.ToString("D"),
                result.Principal.FindFirst(
                    System.Security.Claims.ClaimTypes.NameIdentifier)?.Value);

            Assert.Equal(
                sessionId.ToString("D"),
                result.Principal.FindFirst(
                    SessionAuthenticationHandler.SessionIdClaim)?.Value);

            Assert.NotNull(result.Ticket);

            Assert.Equal(
                SessionAuthenticationHandler.SchemeName,
                result.Ticket.AuthenticationScheme);
        });
    }

    [Fact]
    public async Task AuthenticationHandler_DoesNotExposeToken()
    {
        await WithSessionAsync(async (userId, sessionId, token) =>
        {
            var result = await AuthenticateSessionAsync(token);

            Assert.True(result.Succeeded);
            Assert.NotNull(result.Principal);

            var claims = result.Principal.Claims.ToArray();

            Assert.Equal(2, claims.Length);

            Assert.DoesNotContain(
                claims,
                claim => claim.Value.Contains(
                    token,
                    StringComparison.Ordinal));

            Assert.DoesNotContain(
                claims,
                claim => claim.Type ==
                    System.Security.Claims.ClaimTypes.Role);
        });
    }

    [Fact]
    public async Task AuthenticationHandler_RevokedSession()
    {
        await WithSessionAsync(async (userId, sessionId, token) =>
        {
            Assert.True(
                (await AuthenticateSessionAsync(token)).Succeeded);

            using (var scope =
                _factory.Services.CreateScope())
            {
                VerifyDatabase(scope.ServiceProvider);

                var revocation = scope.ServiceProvider
                    .GetRequiredService<SessionRevocationService>();

                await revocation.RevokeAsync(token);
            }

            var result = await AuthenticateSessionAsync(token);

            Assert.False(result.Succeeded);
            Assert.NotNull(result.Failure);
            Assert.Null(result.Principal);
        });
    }

    [Fact]
    public async Task AuthenticationHandler_ValidTokenOverHttp()
    {
        await WithSessionAsync(async (userId, sessionId, token) =>
        {
            var result = await AuthenticateSessionAsync(
                token,
                https: false);

            Assert.False(result.Succeeded);
            Assert.True(result.None);
            Assert.Null(result.Principal);
        });
    }

    [Fact]
    public async Task AuthenticationHandler_TamperedToken()
    {
        await WithSessionAsync(async (userId, sessionId, token) =>
        {
            var replacement = token[0] == 'A' ? 'B' : 'A';

            var tampered = replacement + token.Substring(1);

            var result = await AuthenticateSessionAsync(tampered);

            Assert.False(result.Succeeded);
            Assert.NotNull(result.Failure);
            Assert.Null(result.Principal);

            Assert.True(
                (await AuthenticateSessionAsync(token)).Succeeded);
        });
    }

    [Fact]
    public async Task AuthenticationHandler_DisabledAccount()
    {
        await WithSessionAsync(async (userId, sessionId, token) =>
        {
            Assert.True(
                (await AuthenticateSessionAsync(token)).Succeeded);

            using (var scope =
                _factory.Services.CreateScope())
            {
                var context = VerifyDatabase(
                    scope.ServiceProvider);

                var user = await context.Users
                    .SingleAsync(x => x.Id == userId);

                user.IsActive = false;

                await context.SaveChangesAsync();
            }

            var result = await AuthenticateSessionAsync(token);

            Assert.False(result.Succeeded);
            Assert.NotNull(result.Failure);
            Assert.Null(result.Principal);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AuthenticationHandler_ExpiredSession(
        bool absoluteExpiration)
    {
        await WithSessionAsync(async (userId, sessionId, token) =>
        {
            Assert.True(
                (await AuthenticateSessionAsync(token)).Succeeded);

            using (var scope =
                _factory.Services.CreateScope())
            {
                var context = VerifyDatabase(
                    scope.ServiceProvider);

                var session = await context.UserSessions
                    .SingleAsync(x => x.Id == sessionId);

                var now = DateTime.UtcNow;

                session.CreatedAtUtc = now.AddDays(-2);
                session.LastSeenAtUtc = now.AddDays(-1);
                session.IdleExpiresAtUtc = now.AddMinutes(-5);

                session.AbsoluteExpiresAtUtc =
                    absoluteExpiration
                        ? now.AddMinutes(-1)
                        : now.AddHours(1);

                await context.SaveChangesAsync();
            }

            var result = await AuthenticateSessionAsync(token);

            Assert.False(result.Succeeded);
            Assert.NotNull(result.Failure);
            Assert.Null(result.Principal);

            Assert.Equal(
                "Invalid session.",
                result.Failure.Message);
        });
    }

    [Fact]
    public async Task AuthenticationHandler_SecurityStampChanged()
    {
        await WithSessionAsync(async (userId, sessionId, token) =>
        {
            Assert.True(
                (await AuthenticateSessionAsync(token)).Succeeded);

            using (var scope =
                _factory.Services.CreateScope())
            {
                var context = VerifyDatabase(
                    scope.ServiceProvider);

                var user = await context.Users
                    .SingleAsync(x => x.Id == userId);

                user.SecurityStamp =
                    Guid.NewGuid().ToString("N");

                await context.SaveChangesAsync();
            }

            var result = await AuthenticateSessionAsync(token);

            Assert.False(result.Succeeded);
            Assert.NotNull(result.Failure);
            Assert.Null(result.Principal);
        });
    }

    [Fact]
    public async Task AuthenticationHandler_UnconfirmedAccount()
    {
        await WithSessionAsync(async (userId, sessionId, token) =>
        {
            Assert.True(
                (await AuthenticateSessionAsync(token)).Succeeded);

            using (var scope =
                _factory.Services.CreateScope())
            {
                var context = VerifyDatabase(
                    scope.ServiceProvider);

                var user = await context.Users
                    .SingleAsync(x => x.Id == userId);

                user.EmailConfirmed = false;

                await context.SaveChangesAsync();
            }

            var result = await AuthenticateSessionAsync(token);

            Assert.False(result.Succeeded);
            Assert.NotNull(result.Failure);
            Assert.Null(result.Principal);
        });
    }

    [Fact]
    public async Task AuthenticationHandler_LockedAccount()
    {
        await WithSessionAsync(async (userId, sessionId, token) =>
        {
            Assert.True(
                (await AuthenticateSessionAsync(token)).Succeeded);

            using (var scope =
                _factory.Services.CreateScope())
            {
                var context = VerifyDatabase(
                    scope.ServiceProvider);

                var user = await context.Users
                    .SingleAsync(x => x.Id == userId);

                user.LockoutEnabled = true;
                user.LockoutEnd =
                    DateTimeOffset.UtcNow.AddMinutes(15);

                await context.SaveChangesAsync();
            }

            var result = await AuthenticateSessionAsync(token);

            Assert.False(result.Succeeded);
            Assert.NotNull(result.Failure);
            Assert.Null(result.Principal);
        });
    }

    [Fact]
    public async Task AuthenticationHandler_MfaEnabled()
    {
        await WithSessionAsync(async (userId, sessionId, token) =>
        {
            Assert.True(
                (await AuthenticateSessionAsync(token)).Succeeded);

            using (var scope =
                _factory.Services.CreateScope())
            {
                var context = VerifyDatabase(
                    scope.ServiceProvider);

                var user = await context.Users
                    .SingleAsync(x => x.Id == userId);

                user.TwoFactorEnabled = true;

                await context.SaveChangesAsync();
            }

            var result = await AuthenticateSessionAsync(token);

            Assert.False(result.Succeeded);
            Assert.NotNull(result.Failure);
            Assert.Null(result.Principal);
        });
    }

    [Fact]
    public async Task AuthenticationHandler_DoesNotRenewSession()
    {
        await WithSessionAsync(async (userId, sessionId, token) =>
        {
            DateTime originalIdle;
            DateTime originalLastSeen;
            string originalHash;

            using (var scope =
                _factory.Services.CreateScope())
            {
                var context = VerifyDatabase(
                    scope.ServiceProvider);

                var session = await context.UserSessions
                    .AsNoTracking()
                    .SingleAsync(x => x.Id == sessionId);

                originalIdle = session.IdleExpiresAtUtc;
                originalLastSeen = session.LastSeenAtUtc;
                originalHash = session.TokenHash;
            }

            for (var i = 0; i < 5; i++)
            {
                Assert.True(
                    (await AuthenticateSessionAsync(token)).Succeeded);
            }

            using var verificationScope =
                _factory.Services.CreateScope();

            var verificationContext = VerifyDatabase(
                verificationScope.ServiceProvider);

            var persisted = await verificationContext.UserSessions
                .AsNoTracking()
                .SingleAsync(x => x.Id == sessionId);

            Assert.Equal(
                originalIdle,
                persisted.IdleExpiresAtUtc);

            Assert.Equal(
                originalLastSeen,
                persisted.LastSeenAtUtc);

            Assert.Equal(
                originalHash,
                persisted.TokenHash);

            Assert.Null(persisted.RevokedAtUtc);
        });
    }

    [Fact]
    public async Task AuthenticationHandler_ConcurrentRequests()
    {
        await WithSessionAsync(async (userId, sessionId, token) =>
        {
            var tasks = Enumerable.Range(0, 10)
                .Select(_ => AuthenticateSessionAsync(token))
                .ToArray();

            var results = await Task.WhenAll(tasks);

            Assert.All(results, result =>
            {
                Assert.True(result.Succeeded);
                Assert.NotNull(result.Principal);

                Assert.Equal(
                    userId.ToString("D"),
                    result.Principal.FindFirst(
                        System.Security.Claims.ClaimTypes.NameIdentifier)?.Value);

                Assert.Equal(
                    sessionId.ToString("D"),
                    result.Principal.FindFirst(
                        SessionAuthenticationHandler.SessionIdClaim)?.Value);
            });
        });
    }

    private async Task<HttpResponseMessage>
        RequestAntiforgeryAsync(string token)
    {
        using var client = _factory.CreateClient(
            new Microsoft.AspNetCore.Mvc.Testing
                .WebApplicationFactoryClientOptions
            {
                BaseAddress = new Uri("https://localhost"),
                AllowAutoRedirect = false,
                HandleCookies = false
            });

        using var request = new HttpRequestMessage(
            HttpMethod.Get,
            "/api/auth/antiforgery");

        request.Headers.TryAddWithoutValidation(
            "Cookie",
            $"{SessionCookieService.CookieName}={token}");

        return await client.SendAsync(request);
    }

    [Fact]
    public async Task AntiforgeryEndpoint_ValidSession()
    {
        await WithSessionAsync(async (_, _, token) =>
        {
            using var response =
                await RequestAntiforgeryAsync(token);

            Assert.Equal(
                System.Net.HttpStatusCode.NoContent,
                response.StatusCode);

            Assert.True(
                response.Headers.TryGetValues(
                    "Set-Cookie",
                    out var values));

            var cookies = Microsoft.Net.Http.Headers
                .SetCookieHeaderValue.ParseList(
                    values!.ToArray());

            Assert.Equal(2, cookies.Count);

            Assert.Single(
                cookies,
                cookie => cookie.Name.ToString() ==
                    "__Host-StockGuard.Antiforgery");

            Assert.Single(
                cookies,
                cookie => cookie.Name.ToString() ==
                    AntiforgeryTokenService.RequestCookieName);

            Assert.Empty(
                await response.Content.ReadAsStringAsync());

            Assert.True(
                response.Headers.CacheControl?.NoStore == true);
        });
    }

    [Fact]
    public async Task AntiforgeryEndpoint_RevokedSession()
    {
        await WithSessionAsync(async (_, _, token) =>
        {
            using (var scope = _factory.Services.CreateScope())
            {
                VerifyDatabase(scope.ServiceProvider);

                var revocation = scope.ServiceProvider
                    .GetRequiredService<SessionRevocationService>();

                await revocation.RevokeAsync(token);
            }

            using var response =
                await RequestAntiforgeryAsync(token);

            Assert.Equal(
                System.Net.HttpStatusCode.Unauthorized,
                response.StatusCode);

            AssertRecoveryCookies(response);
        });
    }

    [Fact]
    public async Task AntiforgeryEndpoint_ExpiredSession()
    {
        await WithSessionAsync(async (_, sessionId, token) =>
        {
            using (var scope = _factory.Services.CreateScope())
            {
                var context = VerifyDatabase(
                    scope.ServiceProvider);

                var session = await context.UserSessions
                    .SingleAsync(x => x.Id == sessionId);

                var now = DateTime.UtcNow;

                session.CreatedAtUtc = now.AddDays(-2);
                session.LastSeenAtUtc = now.AddDays(-1);
                session.IdleExpiresAtUtc = now.AddMinutes(-5);
                session.AbsoluteExpiresAtUtc = now.AddHours(1);

                await context.SaveChangesAsync();
            }

            using var response =
                await RequestAntiforgeryAsync(token);

            Assert.Equal(
                System.Net.HttpStatusCode.Unauthorized,
                response.StatusCode);

            AssertRecoveryCookies(response);
        });
    }

    [Fact]
    public async Task AntiforgeryEndpoint_DisabledAccount()
    {
        await WithSessionAsync(async (userId, _, token) =>
        {
            using (var scope = _factory.Services.CreateScope())
            {
                var context = VerifyDatabase(
                    scope.ServiceProvider);

                var user = await context.Users
                    .SingleAsync(x => x.Id == userId);

                user.IsActive = false;

                await context.SaveChangesAsync();
            }

            using var response =
                await RequestAntiforgeryAsync(token);

            Assert.Equal(
                System.Net.HttpStatusCode.Unauthorized,
                response.StatusCode);

            AssertRecoveryCookies(response);
        });
    }

    [Fact]
    public async Task AntiforgeryEndpoint_ChangedSecurityStamp()
    {
        await WithSessionAsync(async (userId, _, token) =>
        {
            using (var scope = _factory.Services.CreateScope())
            {
                var context = VerifyDatabase(
                    scope.ServiceProvider);

                var user = await context.Users
                    .SingleAsync(x => x.Id == userId);

                user.SecurityStamp =
                    Guid.NewGuid().ToString("N");

                await context.SaveChangesAsync();
            }

            using var response =
                await RequestAntiforgeryAsync(token);

            Assert.Equal(
                System.Net.HttpStatusCode.Unauthorized,
                response.StatusCode);

            AssertRecoveryCookies(response);
        });
    }

    [Fact]
    public async Task AntiforgeryEndpoint_DoesNotRenewSession()
    {
        await WithSessionAsync(async (_, sessionId, token) =>
        {
            using var beforeScope =
                _factory.Services.CreateScope();

            var beforeContext = VerifyDatabase(
                beforeScope.ServiceProvider);

            var before = await beforeContext.UserSessions
                .AsNoTracking()
                .SingleAsync(x => x.Id == sessionId);

            for (var index = 0; index < 3; index++)
            {
                using var response =
                    await RequestAntiforgeryAsync(token);

                Assert.Equal(
                    System.Net.HttpStatusCode.NoContent,
                    response.StatusCode);
            }

            using var afterScope =
                _factory.Services.CreateScope();

            var afterContext = VerifyDatabase(
                afterScope.ServiceProvider);

            var after = await afterContext.UserSessions
                .AsNoTracking()
                .SingleAsync(x => x.Id == sessionId);

            Assert.Equal(
                before.LastSeenAtUtc,
                after.LastSeenAtUtc);

            Assert.Equal(
                before.IdleExpiresAtUtc,
                after.IdleExpiresAtUtc);

            Assert.Equal(
                before.AbsoluteExpiresAtUtc,
                after.AbsoluteExpiresAtUtc);

            Assert.Equal(
                before.TokenHash,
                after.TokenHash);

            Assert.Equal(
                before.RevokedAtUtc,
                after.RevokedAtUtc);
        });
    }

    private async Task<(string Cookie, string Request)>
        GetAuthenticatedAntiforgeryPairAsync(string token)
    {
        using var response =
            await RequestAntiforgeryAsync(token);

        Assert.Equal(
            System.Net.HttpStatusCode.NoContent,
            response.StatusCode);

        Assert.True(
            response.Headers.TryGetValues(
                "Set-Cookie",
                out var values));

        var cookies = Microsoft.Net.Http.Headers
            .SetCookieHeaderValue.ParseList(
                values!.ToArray());

        var securityCookie = Assert.Single(
            cookies,
            cookie => cookie.Name.ToString() ==
                "__Host-StockGuard.Antiforgery");

        var requestCookie = Assert.Single(
            cookies,
            cookie => cookie.Name.ToString() ==
                AntiforgeryTokenService.RequestCookieName);

        return (
            securityCookie.Value.ToString(),
            requestCookie.Value.ToString());
    }

    private async Task<bool> ValidateEndpointTokenAsync(
        string? sessionToken,
        string securityCookie,
        string requestToken)
    {
        using var scope = _factory.Services.CreateScope();

        VerifyDatabase(scope.ServiceProvider);

        var context =
            new Microsoft.AspNetCore.Http.DefaultHttpContext
            {
                RequestServices = scope.ServiceProvider
            };

        context.Request.Scheme = "https";
        context.Request.Method = "POST";

        var cookieHeader =
            $"__Host-StockGuard.Antiforgery={securityCookie}";

        if (sessionToken is not null)
        {
            cookieHeader +=
                $"; {SessionCookieService.CookieName}={sessionToken}";
        }

        context.Request.Headers["Cookie"] = cookieHeader;

        context.Request.Headers[
            AntiforgeryTokenService.RequestHeaderName] =
                requestToken;

        if (sessionToken is not null)
        {
            var authentication = scope.ServiceProvider
                .GetRequiredService<
                    Microsoft.AspNetCore.Authentication
                        .IAuthenticationService>();

            var result = await authentication.AuthenticateAsync(
                context,
                SessionAuthenticationHandler.SchemeName);

            Assert.True(result.Succeeded);
            Assert.NotNull(result.Principal);

            context.User = result.Principal!;
        }

        var validation = scope.ServiceProvider
            .GetRequiredService<AntiforgeryValidationService>();

        return await validation.ValidateAsync(context);
    }

    [Fact]
    public async Task AntiforgeryRoundTrip_ValidSession()
    {
        await WithSessionAsync(async (_, _, token) =>
        {
            var pair =
                await GetAuthenticatedAntiforgeryPairAsync(token);

            Assert.True(
                await ValidateEndpointTokenAsync(
                    token,
                    pair.Cookie,
                    pair.Request));
        });
    }

    [Fact]
    public async Task AntiforgeryRoundTrip_AnonymousRejected()
    {
        await WithSessionAsync(async (_, _, token) =>
        {
            var pair =
                await GetAuthenticatedAntiforgeryPairAsync(token);

            Assert.False(
                await ValidateEndpointTokenAsync(
                    null,
                    pair.Cookie,
                    pair.Request));
        });
    }

    [Fact]
    public async Task AntiforgeryRoundTrip_DifferentAccountRejected()
    {
        await WithSessionAsync(async (_, _, firstToken) =>
        {
            var pair =
                await GetAuthenticatedAntiforgeryPairAsync(
                    firstToken);

            await WithSessionAsync(async (_, _, secondToken) =>
            {
                Assert.False(
                    await ValidateEndpointTokenAsync(
                        secondToken,
                        pair.Cookie,
                        pair.Request));

                var secondPair =
                    await GetAuthenticatedAntiforgeryPairAsync(
                        secondToken);

                Assert.True(
                    await ValidateEndpointTokenAsync(
                        secondToken,
                        secondPair.Cookie,
                        secondPair.Request));
            });
        });
    }

    [Fact]
    public async Task AntiforgeryRoundTrip_TamperedTokenRejected()
    {
        await WithSessionAsync(async (_, _, token) =>
        {
            var pair =
                await GetAuthenticatedAntiforgeryPairAsync(token);

            var replacement =
                pair.Request[0] == 'A' ? 'B' : 'A';

            var tampered =
                replacement + pair.Request.Substring(1);

            Assert.False(
                await ValidateEndpointTokenAsync(
                    token,
                    pair.Cookie,
                    tampered));

            Assert.True(
                await ValidateEndpointTokenAsync(
                    token,
                    pair.Cookie,
                    pair.Request));
        });
    }

    [Fact]
    public async Task AntiforgeryRoundTrip_MixedCookiePairsRejected()
    {
        await WithSessionAsync(async (_, _, token) =>
        {
            var first =
                await GetAuthenticatedAntiforgeryPairAsync(token);

            var second =
                await GetAuthenticatedAntiforgeryPairAsync(token);

            Assert.NotEqual(first.Cookie, second.Cookie);

            Assert.False(
                await ValidateEndpointTokenAsync(
                    token,
                    first.Cookie,
                    second.Request));

            Assert.False(
                await ValidateEndpointTokenAsync(
                    token,
                    second.Cookie,
                    first.Request));

            Assert.True(
                await ValidateEndpointTokenAsync(
                    token,
                    first.Cookie,
                    first.Request));

            Assert.True(
                await ValidateEndpointTokenAsync(
                    token,
                    second.Cookie,
                    second.Request));
        });
    }

    private static void AssertRecoveryCookies(
        HttpResponseMessage response)
    {
        Assert.True(
            response.Headers.TryGetValues(
                "Set-Cookie",
                out var values));

        var cookies = Microsoft.Net.Http.Headers
            .SetCookieHeaderValue.ParseList(
                values!.ToArray());

        Assert.Equal(2, cookies.Count);

        var sessionCookie = Assert.Single(
            cookies,
            c => c.Name.ToString() ==
                "__Host-StockGuard.Session");

        var requestCookie = Assert.Single(
            cookies,
            c => c.Name.ToString() ==
                "XSRF-TOKEN");

        Assert.True(sessionCookie.HttpOnly);
        Assert.False(requestCookie.HttpOnly);

        foreach (var cookie in cookies)
        {
            Assert.True(cookie.Secure);
            Assert.Equal("/", cookie.Path.ToString());
            Assert.False(cookie.Domain.HasValue);

            Assert.True(
                string.IsNullOrEmpty(
                    cookie.Value.ToString()));

            Assert.True(
                (cookie.Expires.HasValue &&
                 cookie.Expires.Value <= DateTimeOffset.UtcNow) ||
                (cookie.MaxAge.HasValue &&
                 cookie.MaxAge.Value <= TimeSpan.Zero));
        }

        Assert.Equal(
            Microsoft.Net.Http.Headers.SameSiteMode.Lax,
            sessionCookie.SameSite);

        Assert.Equal(
            Microsoft.Net.Http.Headers.SameSiteMode.Strict,
            requestCookie.SameSite);

        Assert.True(
            response.Headers.CacheControl?.NoStore == true);
    }
}
