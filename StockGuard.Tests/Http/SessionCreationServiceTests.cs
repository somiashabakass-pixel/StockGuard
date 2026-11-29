using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using StockGuard.Api.Dtos.Auth;
using StockGuard.Api.Services.Auth;
using StockGuard.Infrastructure.Data;
using StockGuard.Infrastructure.Data.Entities;
using Xunit;

namespace StockGuard.Tests.Http;

public sealed class SessionCreationServiceTests
    : IClassFixture<StockGuardApiFactory>
{
    private readonly StockGuardApiFactory _factory;

    private const string TestPassword =
        "secure session integration test passphrase";

    public SessionCreationServiceTests(
        StockGuardApiFactory factory)
    {
        _factory = factory;
    }

    private static StockGuardDbContext VerifyDatabase(
        IServiceProvider services)
    {
        var context =
            services.GetRequiredService<StockGuardDbContext>();

        Assert.Equal(
            "stockguard_test",
            context.Database.GetDbConnection().Database);

        return context;
    }

    private async Task WithUserAsync(
        Func<ApplicationUser, Task> test)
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
            FirstName = "Session",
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
            await test(user);
        }
        finally
        {
            using var cleanup = _factory.Services.CreateScope();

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
                var deleted =
                    await cleanupManager.DeleteAsync(stored);

                Assert.True(deleted.Succeeded);
            }
        }
    }

    private async Task<LoginResult> LoginAsync(
        ApplicationUser user)
    {
        using var scope = _factory.Services.CreateScope();

        VerifyDatabase(scope.ServiceProvider);

        var service = scope.ServiceProvider
            .GetRequiredService<LoginService>();

        return await service.VerifyCredentialsAsync(
            new LoginRequest
            {
                Email = user.Email!,
                Password = TestPassword
            });
    }

    private async Task<SessionCreationResult> CreateAsync(
        LoginResult login,
        bool rememberMe)
    {
        using var scope = _factory.Services.CreateScope();

        VerifyDatabase(scope.ServiceProvider);

        var service = scope.ServiceProvider
            .GetRequiredService<SessionCreationService>();

        return await service.CreateAsync(
            login,
            rememberMe);
    }

    [Fact]
    public void SessionCreationService_CanBeResolved()
    {
        using var scope = _factory.Services.CreateScope();

        VerifyDatabase(scope.ServiceProvider);

        Assert.NotNull(
            scope.ServiceProvider
                .GetRequiredService<SessionCreationService>());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ValidLogin_CreatesPersistedSession(
        bool rememberMe)
    {
        await WithUserAsync(async user =>
        {
            var login = await LoginAsync(user);

            Assert.True(login.Succeeded);

            var result = await CreateAsync(
                login,
                rememberMe);

            Assert.True(result.Succeeded);
            Assert.NotNull(result.SessionId);

            using var scope = _factory.Services.CreateScope();

            var context = VerifyDatabase(
                scope.ServiceProvider);

            var session = await context.UserSessions
                .AsNoTracking()
                .SingleAsync(x => x.Id == result.SessionId);

            Assert.Equal(user.Id, session.UserId);

            Assert.Equal(
                rememberMe,
                session.RememberMe);

            Assert.Matches(
                "^[0-9A-F]{64}$",
                session.TokenHash);

            Assert.Equal(
                user.SecurityStamp,
                session.SecurityStamp);

            Assert.Null(session.RevokedAtUtc);

            Assert.Equal(
                session.CreatedAtUtc,
                session.LastSeenAtUtc);

            var expectedIdle = rememberMe
                ? TimeSpan.FromDays(7)
                : TimeSpan.FromMinutes(30);

            var expectedAbsolute = rememberMe
                ? TimeSpan.FromDays(30)
                : TimeSpan.FromHours(12);

            Assert.Equal(
                expectedIdle,
                session.IdleExpiresAtUtc -
                session.CreatedAtUtc);

            Assert.Equal(
                expectedAbsolute,
                session.AbsoluteExpiresAtUtc -
                session.CreatedAtUtc);
        });
    }

    [Fact]
    public async Task FailedLogin_CannotCreateSession()
    {
        var result = await CreateAsync(
            LoginResult.Failure(),
            false);

        Assert.False(result.Succeeded);
        Assert.Null(result.SessionId);
    }

    [Theory]
    [InlineData("SecurityStamp")]
    [InlineData("Disabled")]
    [InlineData("Unconfirmed")]
    [InlineData("MfaEnabled")]
    public async Task ChangedAccount_RejectsSessionCreation(
        string scenario)
    {
        await WithUserAsync(async user =>
        {
            var login = await LoginAsync(user);

            Assert.True(login.Succeeded);

            using (var scope = _factory.Services.CreateScope())
            {
                var context = VerifyDatabase(
                    scope.ServiceProvider);

                var stored = await context.Users
                    .SingleAsync(x => x.Id == user.Id);

                switch (scenario)
                {
                    case "SecurityStamp":
                        stored.SecurityStamp =
                            Guid.NewGuid().ToString("N");
                        break;

                    case "Disabled":
                        stored.IsActive = false;
                        break;

                    case "Unconfirmed":
                        stored.EmailConfirmed = false;
                        break;

                    case "MfaEnabled":
                        stored.TwoFactorEnabled = true;
                        break;

                    default:
                        throw new ArgumentOutOfRangeException(
                            nameof(scenario));
                }

                await context.SaveChangesAsync();
            }

            var result = await CreateAsync(
                login,
                false);

            Assert.False(result.Succeeded);
            Assert.Null(result.SessionId);

            using var verification =
                _factory.Services.CreateScope();

            var database = VerifyDatabase(
                verification.ServiceProvider);

            Assert.False(
                await database.UserSessions
                    .AnyAsync(x => x.UserId == user.Id));
        });
    }

    [Fact]
    public async Task LockedAccount_CannotCreateSession()
    {
        await WithUserAsync(async user =>
        {
            var login = await LoginAsync(user);

            Assert.True(login.Succeeded);

            using (var scope = _factory.Services.CreateScope())
            {
                VerifyDatabase(scope.ServiceProvider);

                var manager = scope.ServiceProvider
                    .GetRequiredService<UserManager<ApplicationUser>>();

                var stored = await manager.FindByIdAsync(
                    user.Id.ToString());

                Assert.NotNull(stored);

                Assert.True(
                    (await manager.SetLockoutEnabledAsync(
                        stored, true)).Succeeded);

                Assert.True(
                    (await manager.SetLockoutEndDateAsync(
                        stored,
                        DateTimeOffset.UtcNow.AddMinutes(15)))
                    .Succeeded);
            }

            var result = await CreateAsync(login, false);

            Assert.False(result.Succeeded);
            Assert.Null(result.SessionId);

            using var verification =
                _factory.Services.CreateScope();

            var context = VerifyDatabase(
                verification.ServiceProvider);

            Assert.False(
                await context.UserSessions
                    .AnyAsync(x => x.UserId == user.Id));
        });
    }

    [Fact]
    public async Task DeletedAccount_CannotCreateSession()
    {
        await WithUserAsync(async user =>
        {
            var login = await LoginAsync(user);

            Assert.True(login.Succeeded);

            using (var scope = _factory.Services.CreateScope())
            {
                VerifyDatabase(scope.ServiceProvider);

                var manager = scope.ServiceProvider
                    .GetRequiredService<UserManager<ApplicationUser>>();

                var stored = await manager.FindByIdAsync(
                    user.Id.ToString());

                Assert.NotNull(stored);

                Assert.True(
                    (await manager.DeleteAsync(stored))
                    .Succeeded);
            }

            var result = await CreateAsync(login, false);

            Assert.False(result.Succeeded);
            Assert.Null(result.SessionId);
        });
    }

    [Fact]
    public async Task PreCancelledRequest_CreatesNoSession()
    {
        await WithUserAsync(async user =>
        {
            var login = await LoginAsync(user);

            Assert.True(login.Succeeded);

            using var cancellation =
                new CancellationTokenSource();

            cancellation.Cancel();

            using var scope = _factory.Services.CreateScope();

            VerifyDatabase(scope.ServiceProvider);

            var service = scope.ServiceProvider
                .GetRequiredService<SessionCreationService>();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(
                () => service.CreateAsync(
                    login,
                    false,
                    cancellation.Token));

            using var verification =
                _factory.Services.CreateScope();

            var context = VerifyDatabase(
                verification.ServiceProvider);

            Assert.False(
                await context.UserSessions
                    .AnyAsync(x => x.UserId == user.Id));
        });
    }

    [Fact]
    public async Task MultipleLogins_CreateIndependentSessions()
    {
        await WithUserAsync(async user =>
        {
            var firstLogin = await LoginAsync(user);
            var secondLogin = await LoginAsync(user);

            Assert.True(firstLogin.Succeeded);
            Assert.True(secondLogin.Succeeded);

            var first = await CreateAsync(firstLogin, false);
            var second = await CreateAsync(secondLogin, true);

            Assert.True(first.Succeeded);
            Assert.True(second.Succeeded);

            Assert.NotEqual(
                first.SessionId,
                second.SessionId);

            using var scope = _factory.Services.CreateScope();

            var context = VerifyDatabase(
                scope.ServiceProvider);

            var sessions = await context.UserSessions
                .AsNoTracking()
                .Where(x => x.UserId == user.Id)
                .ToListAsync();

            Assert.Equal(2, sessions.Count);

            Assert.Equal(
                2,
                sessions.Select(x => x.TokenHash)
                    .Distinct()
                    .Count());

            Assert.Single(sessions, x => x.RememberMe);

            Assert.Single(sessions, x => !x.RememberMe);
        });
    }

    [Fact]
    public async Task ConcurrentLogins_CreateIndependentSessions()
    {
        await WithUserAsync(async user =>
        {
            var firstLogin = await LoginAsync(user);
            var secondLogin = await LoginAsync(user);

            Assert.True(firstLogin.Succeeded);
            Assert.True(secondLogin.Succeeded);

            var results = await Task.WhenAll(
                CreateAsync(firstLogin, false),
                CreateAsync(secondLogin, false));

            Assert.All(
                results,
                result => Assert.True(result.Succeeded));

            Assert.NotEqual(
                results[0].SessionId,
                results[1].SessionId);

            using var scope = _factory.Services.CreateScope();

            var context = VerifyDatabase(
                scope.ServiceProvider);

            var sessions = await context.UserSessions
                .AsNoTracking()
                .Where(x => x.UserId == user.Id)
                .ToListAsync();

            Assert.Equal(2, sessions.Count);

            Assert.Equal(
                2,
                sessions.Select(x => x.TokenHash)
                    .Distinct()
                    .Count());
        });
    }

    [Fact]
    public async Task SessionResult_DoesNotSerializeToken()
    {
        await WithUserAsync(async user =>
        {
            var login = await LoginAsync(user);

            Assert.True(login.Succeeded);

            var result = await CreateAsync(login, false);

            Assert.True(result.Succeeded);

            var json = System.Text.Json.JsonSerializer
                .Serialize(result);

            using var document =
                System.Text.Json.JsonDocument.Parse(json);

            Assert.DoesNotContain(document.RootElement.EnumerateObject(), x => string.Equals(x.Name, "Token", StringComparison.OrdinalIgnoreCase));
        });
    }

    [Fact]
    public async Task LoginResult_DoesNotSerializeSecurityStamp()
    {
        await WithUserAsync(async user =>
        {
            var login = await LoginAsync(user);

            Assert.True(login.Succeeded);

            var json = System.Text.Json.JsonSerializer
                .Serialize(login);

            using var document =
                System.Text.Json.JsonDocument.Parse(json);

            Assert.DoesNotContain(document.RootElement.EnumerateObject(), x => string.Equals(x.Name, "VerifiedSecurityStamp", StringComparison.OrdinalIgnoreCase));
        });
    }


    [Fact]
    public async Task PersistedSession_StoresOnlyTokenHash()
    {
        await WithUserAsync(async user =>
        {
            var login = await LoginAsync(user);

            Assert.True(login.Succeeded);

            var result = await CreateAsync(login, false);

            Assert.True(result.Succeeded);

            var property = typeof(SessionCreationResult)
                .GetProperty(
                    "Token",
                    System.Reflection.BindingFlags.Instance |
                    System.Reflection.BindingFlags.NonPublic);

            Assert.NotNull(property);

            var token = Assert.IsType<string>(
                property.GetValue(result));

            Assert.Equal(43, token.Length);

            var bytes = Microsoft.AspNetCore.WebUtilities
                .WebEncoders.Base64UrlDecode(token);

            var expectedHash = Convert.ToHexString(
                System.Security.Cryptography.SHA256
                    .HashData(bytes));

            using var scope = _factory.Services.CreateScope();

            var context = VerifyDatabase(
                scope.ServiceProvider);

            var session = await context.UserSessions
                .AsNoTracking()
                .SingleAsync(x => x.Id == result.SessionId);

            Assert.Equal(expectedHash, session.TokenHash);

            Assert.NotEqual(token, session.TokenHash);
        });
    }

    private sealed class FailAfterSessionSaveInterceptor
        : Microsoft.EntityFrameworkCore.Diagnostics.SaveChangesInterceptor
    {
        public bool Triggered { get; private set; }

        public override ValueTask<int> SavedChangesAsync(
            Microsoft.EntityFrameworkCore.Diagnostics.SaveChangesCompletedEventData eventData,
            int result,
            CancellationToken cancellationToken = default)
        {
            if (result > 0 &&
                eventData.Context is not null &&
                eventData.Context.ChangeTracker
                    .Entries<UserSession>().Any())
            {
                Triggered = true;

                throw new InvalidOperationException(
                    "Simulated session persistence failure.");
            }

            return ValueTask.FromResult(result);
        }
    }

    [Fact]
    public async Task PersistenceFailure_RollsBackSession()
    {
        await WithUserAsync(async user =>
        {
            var login = await LoginAsync(user);

            Assert.True(login.Succeeded);

            var interceptor =
                new FailAfterSessionSaveInterceptor();

            using var factory =
                _factory.WithWebHostBuilder(builder =>
                {
                    builder.ConfigureServices(services =>
                    {
                        services.AddDbContext<StockGuardDbContext>(
                            options =>
                                options.AddInterceptors(
                                    interceptor));
                    });
                });

            using var scope = factory.Services.CreateScope();

            VerifyDatabase(scope.ServiceProvider);

            var service = scope.ServiceProvider
                .GetRequiredService<SessionCreationService>();

            var exception =
                await Assert.ThrowsAsync<InvalidOperationException>(
                    () => service.CreateAsync(login, false));

            Assert.Equal(
                "Simulated session persistence failure.",
                exception.Message);

            Assert.True(interceptor.Triggered);

            using var verification =
                _factory.Services.CreateScope();

            var context = VerifyDatabase(
                verification.ServiceProvider);

            Assert.False(
                await context.UserSessions
                    .AnyAsync(x => x.UserId == user.Id));
        });
    }

    [Fact]
    public async Task CommittedSecurityStampChange_RejectsWaitingSession()
    {
        await WithUserAsync(async user =>
        {
            var login = await LoginAsync(user);

            Assert.True(login.Succeeded);

            using var updateScope =
                _factory.Services.CreateScope();

            var context = VerifyDatabase(
                updateScope.ServiceProvider);

            using var timeout =
                new CancellationTokenSource(
                    TimeSpan.FromSeconds(20));

            await using var transaction =
                await context.Database.BeginTransactionAsync(
                    timeout.Token);

            var stored = await context.Users
                .SingleAsync(
                    x => x.Id == user.Id,
                    timeout.Token);

            stored.SecurityStamp =
                Guid.NewGuid().ToString("N");

            await context.SaveChangesAsync(
                timeout.Token);

            using var creationScope =
                _factory.Services.CreateScope();

            VerifyDatabase(
                creationScope.ServiceProvider);

            var service = creationScope.ServiceProvider
                .GetRequiredService<SessionCreationService>();

            var pending = service.CreateAsync(
                login,
                false,
                timeout.Token);

            try
            {
                await Task.Delay(200, timeout.Token);

                await transaction.CommitAsync(
                    timeout.Token);

                var result = await pending;

                Assert.False(result.Succeeded);
                Assert.Null(result.SessionId);
            }
            finally
            {
                if (!pending.IsCompleted)
                {
                    timeout.Cancel();

                    try
                    {
                        await pending;
                    }
                    catch (OperationCanceledException)
                    {
                    }
                }
            }

            using var verification =
                _factory.Services.CreateScope();

            var database = VerifyDatabase(
                verification.ServiceProvider);

            Assert.False(
                await database.UserSessions
                    .AnyAsync(x => x.UserId == user.Id));
        });
    }

}
