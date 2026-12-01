using Microsoft.EntityFrameworkCore;
using StockGuard.Infrastructure.Data;

namespace StockGuard.Api.Services.Auth;

public sealed class SessionValidationService
{
    private readonly StockGuardDbContext _context;
    private readonly SessionTokenGenerator _tokenGenerator;
    private readonly TimeProvider _clock;

    public SessionValidationService(
        StockGuardDbContext context,
        SessionTokenGenerator tokenGenerator,
        TimeProvider? clock = null)
    {
        _context = context;
        _tokenGenerator = tokenGenerator;
        _clock = clock ?? TimeProvider.System;
    }

    public async Task<SessionValidationResult> ValidateAsync(
        string? token,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!_tokenGenerator.TryHashToken(
            token,
            out var tokenHash))
        {
            return SessionValidationResult.Failure();
        }

        var session = await _context.UserSessions
            .AsNoTracking()
            .Include(x => x.User)
            .AsSingleQuery()
            .SingleOrDefaultAsync(
                x => x.TokenHash == tokenHash,
                cancellationToken);

        if (session is null)
        {
            return SessionValidationResult.Failure();
        }

        var now = _clock.GetUtcNow().UtcDateTime;

        if (session.RevokedAtUtc.HasValue ||
            session.IdleExpiresAtUtc <= now ||
            session.AbsoluteExpiresAtUtc <= now ||
            session.CreatedAtUtc > now ||
            session.LastSeenAtUtc > now)
        {
            return SessionValidationResult.Failure();
        }

        var user = session.User;

        if (user is null ||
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

        cancellationToken.ThrowIfCancellationRequested();

        return SessionValidationResult.Success(
            session.Id,
            session.UserId,
            session.IdleExpiresAtUtc,
            session.AbsoluteExpiresAtUtc);
    }
}
