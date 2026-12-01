using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using StockGuard.Api.Services.Auth;
using StockGuard.Api.Services.Authorization;
using StockGuard.Infrastructure.Data;

namespace StockGuard.Api.Controllers;

[ApiController]
[Route("api/organizations/{organizationId:guid}/settings")]
[Authorize(Policy = "Organization.ManageOrganizationSettings")]
[ResponseCache(
    NoStore = true,
    Location = ResponseCacheLocation.None)]
public sealed class OrganizationSettingsController : ControllerBase
{
    private const OrganizationPermission RequiredPermission =
        OrganizationPermission.ManageOrganizationSettings;

    private readonly StockGuardDbContext _db;
    private readonly OrganizationContextResolver _resolver;
    private readonly OrganizationPermissionService _permissions;
    private readonly AntiforgeryValidationService _antiforgery;
    private readonly OrganizationManagementAuthorizationService _authorization;

    public OrganizationSettingsController(
        StockGuardDbContext db,
        OrganizationContextResolver resolver,
        OrganizationPermissionService permissions,
        AntiforgeryValidationService antiforgery,
        OrganizationManagementAuthorizationService authorization)
    {
        _db = db;
        _resolver = resolver;
        _permissions = permissions;
        _antiforgery = antiforgery;
        _authorization = authorization;
    }

    [HttpGet]
    public async Task<IActionResult> GetSettings(
        Guid organizationId,
        CancellationToken cancellationToken)
    {
        SetSecurityHeaders();

        if (!IsSecureRequest())
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }

        var verified = await ResolveAsync(
            organizationId, cancellationToken);

        if (verified is null)
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }

        var settings = await _db.Organizations
            .AsNoTracking()
            .Where(x =>
                x.Id == verified.OrganizationId &&
                x.IsActive)
            .Select(x => new
            {
                organizationId = x.Id,
                name = x.Name,
                createdAtUtc = x.CreatedAtUtc
            })
            .SingleOrDefaultAsync(cancellationToken);

        if (settings is null)
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }

        return Ok(settings);
    }

    [HttpPut]
    [RequestSizeLimit(4096)]
    public async Task<IActionResult> UpdateSettings(
        Guid organizationId,
        [FromBody] UpdateOrganizationSettingsRequest request,
        CancellationToken cancellationToken)
    {
        SetSecurityHeaders();

        if (!IsSecureRequest())
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }

        var verified = await ResolveAsync(
            organizationId, cancellationToken);

        if (verified is null ||
            !await _antiforgery.ValidateAsync(HttpContext))
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }

        var name = request.Name?.Trim();

        if (string.IsNullOrWhiteSpace(name) ||
            name.Length > 200 ||
            name.Any(char.IsControl))
        {
            return BadRequest(new
            {
                error = "Organization name must contain 1 to 200 valid characters."
            });
        }

        await using var transaction =
            await _authorization.AcquireAsync(
                HttpContext,
                verified,
                RequiredPermission,
                cancellationToken);

        if (transaction is null)
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }

        var organization = await _db.Organizations
            .SingleOrDefaultAsync(
                x => x.Id == verified.OrganizationId &&
                     x.IsActive,
                cancellationToken);

        if (organization is null)
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }

        organization.Name = name;

        await _db.SaveChangesAsync(cancellationToken);

        if (!await _authorization.TryCommitAsync(
                transaction,
                HttpContext,
                verified,
                RequiredPermission,
                cancellationToken))
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }

        return Ok(new
        {
            organizationId = organization.Id,
            name = organization.Name,
            createdAtUtc = organization.CreatedAtUtc
        });
    }

    private async Task<VerifiedOrganizationContext?> ResolveAsync(
        Guid organizationId,
        CancellationToken cancellationToken)
    {
        var verified = await _resolver.ResolveAsync(
            HttpContext,
            organizationId,
            cancellationToken);

        if (verified is null ||
            verified.OrganizationId != organizationId ||
            !_permissions.HasPermission(
                verified, RequiredPermission))
        {
            return null;
        }

        return verified;
    }

    private bool IsSecureRequest()
    {
        if (!Request.IsHttps)
        {
            return false;
        }

        if (Request.Headers.TryGetValue(
                "Sec-Fetch-Site", out var fetchSite))
        {
            return fetchSite.Count == 1 &&
                string.Equals(
                    fetchSite[0],
                    "same-origin",
                    StringComparison.Ordinal);
        }

        return true;
    }

    private void SetSecurityHeaders()
    {
        Response.Headers["Cache-Control"] = "no-store";
        Response.Headers["Pragma"] = "no-cache";
    }

    public sealed record UpdateOrganizationSettingsRequest(
        string? Name);
}
