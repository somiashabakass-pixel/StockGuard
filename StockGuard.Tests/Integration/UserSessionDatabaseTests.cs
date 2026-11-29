using Microsoft.EntityFrameworkCore;
using Npgsql;
using StockGuard.Infrastructure.Data;
using StockGuard.Infrastructure.Data.Entities;
using Xunit;

namespace StockGuard.Tests.Integration;

public sealed class UserSessionDatabaseTests
{
    private static ApplicationUser CreateUser()
    {
        var email = $"{Guid.NewGuid():N}@example.test";

        return new ApplicationUser
        {
            FirstName = "Session",
            LastName = "Test",
            Email = email,
            NormalizedEmail = email.ToUpperInvariant(),
            UserName = email,
            NormalizedUserName = email.ToUpperInvariant(),
            SecurityStamp = Guid.NewGuid().ToString("N"),
            IsActive = true,
            EmailConfirmed = true
        };
    }

    private static UserSession CreateSession(ApplicationUser user)
    {
        var now = DateTime.UtcNow;

        return new UserSession
        {
            UserId = user.Id,
            TokenHash = Convert.ToHexString(
                System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)),
            SecurityStamp = user.SecurityStamp!,
            CreatedAtUtc = now,
            LastSeenAtUtc = now,
            IdleExpiresAtUtc = now.AddMinutes(30),
            AbsoluteExpiresAtUtc = now.AddHours(12),
            RememberMe = false
        };
    }

    private static async Task AssertDatabaseErrorAsync(
        StockGuardDbContext context,
        string expectedState,
        string expectedConstraint)
    {
        var exception = await Assert.ThrowsAsync<DbUpdateException>(
            async () => await context.SaveChangesAsync());

        var postgres = Assert.IsType<PostgresException>(
            exception.InnerException);

        Assert.Equal(expectedState, postgres.SqlState);
        Assert.Equal(expectedConstraint, postgres.ConstraintName);
    }

    [Fact]
    public async Task ValidSession_IsPersisted()
    {
        await using var context = TestDatabase.CreateContext();
        await using var transaction =
            await context.Database.BeginTransactionAsync();

        var user = CreateUser();
        context.Users.Add(user);
        await context.SaveChangesAsync();

        var session = CreateSession(user);
        context.UserSessions.Add(session);
        await context.SaveChangesAsync();

        context.ChangeTracker.Clear();

        var stored = await context.UserSessions
            .SingleAsync(x => x.Id == session.Id);

        Assert.Equal(user.Id, stored.UserId);
        Assert.Equal(session.TokenHash, stored.TokenHash);
        Assert.Equal(session.SecurityStamp, stored.SecurityStamp);
        Assert.Null(stored.RevokedAtUtc);
        Assert.False(stored.RememberMe);

        await transaction.RollbackAsync();
    }

    [Fact]
    public async Task DuplicateTokenHash_IsRejected()
    {
        await using var context = TestDatabase.CreateContext();
        await using var transaction =
            await context.Database.BeginTransactionAsync();

        var user = CreateUser();
        context.Users.Add(user);
        await context.SaveChangesAsync();

        var first = CreateSession(user);
        context.UserSessions.Add(first);
        await context.SaveChangesAsync();

        var duplicate = CreateSession(user);
        duplicate.TokenHash = first.TokenHash;

        context.UserSessions.Add(duplicate);

        await AssertDatabaseErrorAsync(
            context,
            PostgresErrorCodes.UniqueViolation,
            "UX_user_sessions_token_hash");

        await transaction.RollbackAsync();
    }

    [Theory]
    [InlineData("TokenHash", "CK_user_sessions_token_hash")]
    [InlineData("SecurityStamp", "CK_user_sessions_security_stamp")]
    [InlineData("LastSeen", "CK_user_sessions_last_seen")]
    [InlineData("IdleExpiration", "CK_user_sessions_idle_expiration")]
    [InlineData("AbsoluteExpiration", "CK_user_sessions_absolute_expiration")]
    [InlineData("Revocation", "CK_user_sessions_revocation")]
    public async Task InvalidSession_IsRejected(
        string scenario,
        string constraint)
    {
        await using var context = TestDatabase.CreateContext();
        await using var transaction =
            await context.Database.BeginTransactionAsync();

        var user = CreateUser();
        context.Users.Add(user);
        await context.SaveChangesAsync();

        var session = CreateSession(user);

        switch (scenario)
        {
            case "TokenHash":
                session.TokenHash = "INVALID";
                break;

            case "SecurityStamp":
                session.SecurityStamp = string.Empty;
                break;

            case "LastSeen":
                session.LastSeenAtUtc =
                    session.CreatedAtUtc.AddMinutes(-1);
                break;

            case "IdleExpiration":
                session.IdleExpiresAtUtc =
                    session.CreatedAtUtc;
                break;

            case "AbsoluteExpiration":
                session.AbsoluteExpiresAtUtc =
                    session.IdleExpiresAtUtc.AddMinutes(-1);
                break;

            case "Revocation":
                session.RevokedAtUtc =
                    session.CreatedAtUtc.AddMinutes(-1);
                break;

            default:
                throw new ArgumentOutOfRangeException(nameof(scenario));
        }

        context.UserSessions.Add(session);

        await AssertDatabaseErrorAsync(
            context,
            PostgresErrorCodes.CheckViolation,
            constraint);

        await transaction.RollbackAsync();
    }

    [Fact]
    public async Task NonexistentUser_IsRejected()
    {
        await using var context = TestDatabase.CreateContext();
        await using var transaction =
            await context.Database.BeginTransactionAsync();

        var user = CreateUser();
        var session = CreateSession(user);

        context.UserSessions.Add(session);

        await AssertDatabaseErrorAsync(
            context,
            PostgresErrorCodes.ForeignKeyViolation,
            "FK_user_sessions_users_UserId");

        await transaction.RollbackAsync();
    }

    [Fact]
    public async Task UserWithSession_CannotBeDeleted()
    {
        await using var context = TestDatabase.CreateContext();
        await using var transaction =
            await context.Database.BeginTransactionAsync();

        var user = CreateUser();
        context.Users.Add(user);
        await context.SaveChangesAsync();

        var session = CreateSession(user);
        context.UserSessions.Add(session);
        await context.SaveChangesAsync();

        var userId = user.Id;

        context.ChangeTracker.Clear();

        var storedUser = await context.Users
            .SingleAsync(x => x.Id == userId);

        context.Users.Remove(storedUser);

        await AssertDatabaseErrorAsync(
            context,
            PostgresErrorCodes.RestrictViolation,
            "FK_user_sessions_users_UserId");

        await transaction.RollbackAsync();
    }
}