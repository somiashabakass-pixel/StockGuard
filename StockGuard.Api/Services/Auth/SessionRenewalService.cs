using System.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using StockGuard.Infrastructure.Data;

namespace StockGuard.Api.Services.Auth;

public sealed class SessionRenewalService
{
    private readonly StockGuardDbContext _context;
    private readonly SessionTokenGenerator _tokenGenerator;
    private readonly SessionOptions _options;

    public SessionRenewalService(
        StockGuardDbContext context,
        SessionTokenGenerator tokenGenerator,
        IOptions<SessionOptions> options)
    {
        _context = context;
        _tokenGenerator = tokenGenerator;
        _options = options.Value;
    }

    public async Task<SessionValidationResult> RenewAsync(
        string? token,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (_context.ChangeTracker.HasChanges())
        {
            throw new InvalidOperationException(
                "Session operations require a clean database context.");
        }

        if (!_tokenGenerator.TryHashToken(
            token,
            out var tokenHash))
        {
            return SessionValidationResult.Failure();
        }

        var identity = await _context.UserSessions
            .AsNoTracking()
            .Where(x => x.TokenHash == tokenHash)
            .Select(x => new
            {
                x.Id,
                x.UserId
            })
            .SingleOrDefaultAsync(cancellationToken);

        if (identity is null)
        {
            return SessionValidationResult.Failure();
        }

        await using var transaction =
            await _context.Database.BeginTransactionAsync(
                IsolationLevel.ReadCommitted,
                cancellationToken);

        var users = await _context.Users
            .FromSqlInterpolated(
                $"""
                SELECT *
                FROM users
                WHERE "Id" = {identity.UserId}
                FOR UPDATE
                """)
            .AsTracking()
            .ToListAsync(cancellationToken);

        var user = users.SingleOrDefault();

        if (user is null)
        {
            return SessionValidationResult.Failure();
        }

        await _context.Entry(user)
            .ReloadAsync(cancellationToken);

        var sessions = await _context.UserSessions
            .FromSqlInterpolated(
                $"""
                SELECT *
                FROM user_sessions
                WHERE "Id" = {identity.Id}
                FOR UPDATE
                """)
            .AsTracking()
            .ToListAsync(cancellationToken);

        var session = sessions.SingleOrDefault();

        if (session is null)
        {
            return SessionValidationResult.Failure();
        }

        await _context.Entry(session)
            .ReloadAsync(cancellationToken);

        var now = DateTime.UtcNow;

        if (session.UserId != user.Id ||
            !string.Equals(
                session.TokenHash,
                tokenHash,
                StringComparison.Ordinal) ||
            session.RevokedAtUtc.HasValue ||
            session.IdleExpiresAtUtc <= now ||
            session.AbsoluteExpiresAtUtc <= now ||
            session.CreatedAtUtc > now ||
            session.LastSeenAtUtc > now ||
            !user.IsActive ||
            !user.EmailConfirmed ||
            user.TwoFactorEnabled ||
            (user.LockoutEnabled &&
             user.LockoutEnd.HasValue &&
             user.LockoutEnd.Value > new DateTimeOffset(now)) ||
            string.IsNullOrWhiteSpace(user.SecurityStamp) ||
            !string.Equals(
                user.SecurityStamp,
                session.SecurityStamp,
                StringComparison.Ordinal))
        {
            return SessionValidationResult.Failure();
        }

        var idleLifetime = session.RememberMe
            ? _options.RememberMeIdleTimeout
            : _options.StandardIdleTimeout;

        var proposedExpiration = now.Add(idleLifetime);

        if (proposedExpiration >
            session.AbsoluteExpiresAtUtc)
        {
            proposedExpiration =
                session.AbsoluteExpiresAtUtc;
        }

        var renewalInterval = TimeSpan.FromTicks(
            Math.Min(
                TimeSpan.FromMinutes(5).Ticks,
                idleLifetime.Ticks / 4));

        if (now - session.LastSeenAtUtc < renewalInterval &&
            session.IdleExpiresAtUtc > now.Add(renewalInterval) &&
            session.IdleExpiresAtUtc <= proposedExpiration)
        {
            await transaction.CommitAsync(cancellationToken);

            return SessionValidationResult.Success(
                session.Id,
                session.UserId,
                session.IdleExpiresAtUtc,
                session.AbsoluteExpiresAtUtc);
        }

        session.LastSeenAtUtc = now;

        session.IdleExpiresAtUtc = proposedExpiration;

        await _context.SaveChangesAsync(
            cancellationToken);

        await transaction.CommitAsync(
            cancellationToken);

        return SessionValidationResult.Success(
            session.Id,
            session.UserId,
            session.IdleExpiresAtUtc,
            session.AbsoluteExpiresAtUtc);
    }
}