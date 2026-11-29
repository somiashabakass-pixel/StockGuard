using System.Data;
using Microsoft.EntityFrameworkCore;
using StockGuard.Infrastructure.Data;

namespace StockGuard.Api.Services.Auth;

public sealed class SessionRevocationService
{
    private readonly StockGuardDbContext _context;
    private readonly SessionTokenGenerator _tokenGenerator;

    public SessionRevocationService(
        StockGuardDbContext context,
        SessionTokenGenerator tokenGenerator)
    {
        _context = context;
        _tokenGenerator = tokenGenerator;
    }

    public async Task RevokeAsync(
        string? token,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!_tokenGenerator.TryHashToken(
            token,
            out var tokenHash))
        {
            return;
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
            return;
        }

        EnsureNoTrackedSessions(
            identity.UserId,
            identity.Id);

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
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        var user = users.SingleOrDefault();

        if (user is null)
        {
            return;
        }

        var sessions = await _context.UserSessions
            .FromSqlInterpolated(
                $"""
                SELECT *
                FROM user_sessions
                WHERE "Id" = {identity.Id}
                FOR UPDATE
                """)
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        var session = sessions.SingleOrDefault();

        if (session is null)
        {
            return;
        }



        if (session.UserId != identity.UserId ||
            !string.Equals(
                session.TokenHash,
                tokenHash,
                StringComparison.Ordinal))
        {
            return;
        }

        if (session.RevokedAtUtc.HasValue)
        {
            await transaction.CommitAsync(
                cancellationToken);

            return;
        }

        var now = DateTime.UtcNow;

        var affectedSessions = await _context.UserSessions
            .Where(x =>
                x.Id == identity.Id &&
                x.UserId == identity.UserId &&
                x.TokenHash == tokenHash &&
                x.RevokedAtUtc == null)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(
                    x => x.RevokedAtUtc,
                    x => (DateTime?)(
                        x.CreatedAtUtc > now
                            ? x.CreatedAtUtc
                            : now)),
                cancellationToken);

        if (affectedSessions != 1)
        {
            throw new InvalidOperationException(
                "Unexpected session revocation result.");
        }

        await transaction.CommitAsync(
            cancellationToken);
    }

    internal async Task<int> RevokeAllAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (userId == Guid.Empty)
        {
            return 0;
        }

        EnsureNoTrackedSessions(userId);

        await using var transaction =
            await _context.Database.BeginTransactionAsync(
                IsolationLevel.ReadCommitted,
                cancellationToken);

        var users = await _context.Users
            .FromSqlInterpolated(
                $"""
                SELECT *
                FROM users
                WHERE "Id" = {userId}
                FOR UPDATE
                """)
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        if (users.Count == 0)
        {
            return 0;
        }

        var now = DateTime.UtcNow;

        var affectedSessions = await _context.UserSessions
            .Where(x =>
                x.UserId == userId &&
                x.RevokedAtUtc == null)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(
                    x => x.RevokedAtUtc,
                    x => (DateTime?)(
                        x.CreatedAtUtc > now
                            ? x.CreatedAtUtc
                            : now)),
                cancellationToken);

        await transaction.CommitAsync(
            cancellationToken);

        return affectedSessions;
    }


    private void EnsureNoTrackedSessions(
        Guid userId,
        Guid? sessionId = null)
    {
        var hasTrackedSessions = _context.ChangeTracker
            .Entries<StockGuard.Infrastructure.Data.Entities.UserSession>()
            .Any(entry =>
                sessionId.HasValue
                    ? entry.Entity.Id == sessionId.Value
                    : entry.Entity.UserId == userId ||
                      entry.Property(x => x.UserId)
                          .OriginalValue == userId);

        if (hasTrackedSessions)
        {
            throw new InvalidOperationException(
                "Session revocation requires untracked target sessions.");
        }
    }

}
