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

        var profile = await _context.Users
            .AsNoTracking()
            .Where(user =>
                user.Id == userId &&
                user.IsActive &&
                user.EmailConfirmed)
            .Select(user => new
            {
                userId = user.Id,
                firstName = user.FirstName,
                lastName = user.LastName,
                email = user.Email
            })
            .SingleOrDefaultAsync(cancellationToken);

        if (profile is null)
        {
            return Unauthorized();
        }

        return Ok(profile);
    }
}