using System.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using StockGuard.Infrastructure.Data;
using StockGuard.Infrastructure.Data.Entities;

namespace StockGuard.Api.Services.Auth;

public sealed class SessionCreationService
{
    private readonly StockGuardDbContext _context;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly SignInManager<ApplicationUser> _signInManager;
    private readonly SessionTokenGenerator _tokenGenerator;
    private readonly SessionOptions _options;

    public SessionCreationService(
        StockGuardDbContext context,
        UserManager<ApplicationUser> userManager,
        SignInManager<ApplicationUser> signInManager,
        SessionTokenGenerator tokenGenerator,
        IOptions<SessionOptions> options)
    {
        _context = context;
        _userManager = userManager;
        _signInManager = signInManager;
        _tokenGenerator = tokenGenerator;
        _options = options.Value;
    }

    public async Task<SessionCreationResult> CreateAsync(
        LoginResult login,
        bool rememberMe,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(login);

        cancellationToken.ThrowIfCancellationRequested();

        if (_context.ChangeTracker.HasChanges())
        {
            throw new InvalidOperationException(
                "Session operations require a clean database context.");
        }

        if (!login.Succeeded ||
            login.UserId is not Guid userId ||
            userId == Guid.Empty ||
            string.IsNullOrWhiteSpace(
                login.VerifiedSecurityStamp))
        {
            return SessionCreationResult.Failure();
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
                WHERE "Id" = {userId}
                FOR UPDATE
                """)
            .AsTracking()
            .ToListAsync(cancellationToken);

        var user = users.SingleOrDefault();

        if (user is null)
        {
            return SessionCreationResult.Failure();
        }

        await _context.Entry(user)
            .ReloadAsync(cancellationToken);

        if (!user.IsActive ||
            !await _signInManager.CanSignInAsync(user) ||
            await _userManager.IsLockedOutAsync(user) ||
            user.TwoFactorEnabled ||
            !string.Equals(
                user.SecurityStamp,
                login.VerifiedSecurityStamp,
                StringComparison.Ordinal))
        {
            return SessionCreationResult.Failure();
        }

        var now = DateTime.UtcNow;

        var idleLifetime = rememberMe
            ? _options.RememberMeIdleTimeout
            : _options.StandardIdleTimeout;

        var absoluteLifetime = rememberMe
            ? _options.RememberMeAbsoluteLifetime
            : _options.StandardAbsoluteLifetime;

        var absoluteExpiration = now.Add(
            absoluteLifetime);

        var idleExpiration = now.Add(
            idleLifetime);

        if (idleExpiration > absoluteExpiration)
        {
            idleExpiration = absoluteExpiration;
        }

        var token = _tokenGenerator.GenerateToken();

        if (!_tokenGenerator.TryHashToken(
            token,
            out var tokenHash))
        {
            throw new InvalidOperationException(
                "Session token generation failed.");
        }

        var session = new UserSession
        {
            UserId = user.Id,
            TokenHash = tokenHash,
            SecurityStamp = login.VerifiedSecurityStamp,
            CreatedAtUtc = now,
            LastSeenAtUtc = now,
            IdleExpiresAtUtc = idleExpiration,
            AbsoluteExpiresAtUtc = absoluteExpiration,
            RememberMe = rememberMe,
            RevokedAtUtc = null
        };

        _context.UserSessions.Add(session);

        await _context.SaveChangesAsync(
            cancellationToken);

        await transaction.CommitAsync(
            cancellationToken);

        return SessionCreationResult.Success(
            session.Id,
            token,
            idleExpiration,
            absoluteExpiration);
    }
}