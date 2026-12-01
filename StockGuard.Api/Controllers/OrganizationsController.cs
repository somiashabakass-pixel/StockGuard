using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using StockGuard.Api.Services.Auth;
using StockGuard.Api.Services.Authorization;

namespace StockGuard.Api.Controllers;

[ApiController]
[Route("api/organizations")]
[Authorize(
    AuthenticationSchemes =
        SessionAuthenticationHandler.SchemeName)]
public sealed class OrganizationsController : ControllerBase
{
    private readonly OrganizationMembershipService _memberships;

    public OrganizationsController(
        OrganizationMembershipService memberships)
    {
        _memberships = memberships;
    }

    [HttpGet]
    [ResponseCache(
        NoStore = true,
        Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> GetOrganizations(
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
            !Guid.TryParseExact(
                identifiers[0].Value,
                "D",
                out var userId) ||
            userId == Guid.Empty)
        {
            return Unauthorized();
        }

        var memberships =
            await _memberships.GetActiveOrganizationsAsync(
                userId,
                cancellationToken);

        var organizations = memberships
            .Select(membership => new
            {
                organizationId = membership.OrganizationId,
                name = membership.OrganizationName,
                role = membership.Role.ToString()
            })
            .ToArray();

        return Ok(organizations);
    }

    [HttpGet("{organizationId:guid}")]
    [Authorize(Policy = "Organization.ViewDashboard")]
    [ResponseCache(
        NoStore = true,
        Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> GetOrganizationContext(
        Guid organizationId,
        [FromServices] OrganizationContextResolver resolver,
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

        if (organizationId == Guid.Empty)
        {
            return StatusCode(
                StatusCodes.Status403Forbidden);
        }

        var verified = await resolver.ResolveAsync(
            HttpContext,
            organizationId,
            cancellationToken);

        if (verified is null ||
            verified.OrganizationId != organizationId)
        {
            return StatusCode(
                StatusCodes.Status403Forbidden);
        }

        return Ok(new
        {
            organizationId = verified.OrganizationId,
            role = verified.Role.ToString()
        });
    }
}
