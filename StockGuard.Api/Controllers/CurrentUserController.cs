using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using StockGuard.Api.Services.Auth;
using StockGuard.Infrastructure.Data;

namespace StockGuard.Api.Controllers;

[ApiController]
[Route("api/auth")]
[Authorize(
    AuthenticationSchemes =
        SessionAuthenticationHandler.SchemeName)]
public sealed class CurrentUserController : ControllerBase
{
    private readonly StockGuardDbContext _context;

    public CurrentUserController(
        StockGuardDbContext context)
    {
        _context = context;
    }

    [HttpGet("me")]
    [ResponseCache(
        NoStore = true,
        Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> GetCurrentUser(
        CancellationToken cancellationToken)
    {
        Response.Headers["Cache-Control"] = "no-store";
        Response.Headers["Pragma"] = "no-cache";

        cancellationToken.ThrowIfCancellationRequested();

        if (!Request.IsHttps)
        {
            return Unauthorized();
        }

        if (Request.Headers.TryGetValue(
            "Sec-Fetch-Site", out var fetchSite))
        {
            if (fetchSite.Count != 1 ||
                !string.Equals(
                    fetchSite[0],
                    "same-origin",
                    StringComparison.Ordinal))
            {
                return StatusCode(
                    StatusCodes.Status403Forbidden);
            }
        }

        var identities = User.Identities
            .Where(identity => identity.IsAuthenticated)
            .ToArray();

        if (identities.Length != 1 ||
            identities[0].AuthenticationType !=
                SessionAuthenticationHandler.SchemeName)
        {
            return Unauthorized();
        }

        var identifiers = identities[0]
            .FindAll(ClaimTypes.NameIdentifier)
            .ToArray();

        if (identifiers.Length != 1 ||
            !Guid.TryParse(
                identifiers[0].Value,
                out var userId) ||
            userId == Guid.Empty)
        {
            return Unauthorized();
        }

        var sessionIdentifiers = identities[0]
            .FindAll(SessionAuthenticationHandler.SessionIdClaim)
            .ToArray();

        if (sessionIdentifiers.Length != 1 ||
            !Guid.TryParse(
                sessionIdentifiers[0].Value,
                out var sessionId) ||
            sessionId == Guid.Empty)
        {
            return Unauthorized();
        }

        var now = DateTime.UtcNow;

        var profile = await _context.UserSessions
            .AsNoTracking()
            .Where(session =>
                session.Id == sessionId &&
                session.UserId == userId &&
                session.RevokedAtUtc == null &&
                session.IdleExpiresAtUtc > now &&
                session.AbsoluteExpiresAtUtc > now &&
                session.CreatedAtUtc <= now &&
                session.LastSeenAtUtc <= now &&
                session.User.IsActive &&
                session.User.EmailConfirmed &&
                !session.User.TwoFactorEnabled &&
                (!session.User.LockoutEnabled ||
                 session.User.LockoutEnd == null ||
                 session.User.LockoutEnd <= new DateTimeOffset(now)) &&
                session.User.SecurityStamp != null &&
                session.User.SecurityStamp.Trim() != "" &&
                session.User.SecurityStamp == session.SecurityStamp)
            .Select(session => new
            {
                userId = session.UserId,
                firstName = session.User.FirstName,
                lastName = session.User.LastName,
                email = session.User.Email,
                idleExpiresAtUtc = session.IdleExpiresAtUtc,
                absoluteExpiresAtUtc = session.AbsoluteExpiresAtUtc
            })
            .SingleOrDefaultAsync(cancellationToken);

        if (profile is null)
        {
            return Unauthorized();
        }

        return Ok(profile);
    }
}