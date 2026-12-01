using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using StockGuard.Api.Services.Auth;
using StockGuard.Api.Services.Authorization;
using StockGuard.Infrastructure.Data;
using StockGuard.Infrastructure.Data.Entities;

namespace StockGuard.Api.Controllers;

[ApiController]
[Route("api/organizations/{organizationId:guid}/members")]
[Authorize(Policy = "Organization.ManageTeamMembers")]
[ResponseCache(
    NoStore = true,
    Location = ResponseCacheLocation.None)]
public sealed class OrganizationMembersController : ControllerBase
{
    private const OrganizationPermission RequiredPermission =
        OrganizationPermission.ManageTeamMembers;

    private readonly StockGuardDbContext _db;
    private readonly OrganizationContextResolver _resolver;
    private readonly OrganizationPermissionService _permissions;
    private readonly AntiforgeryValidationService _antiforgery;
    private readonly OrganizationManagementAuthorizationService _authorization;

    public OrganizationMembersController(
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
    public async Task<IActionResult> GetMembers(
        Guid organizationId,
        CancellationToken cancellationToken)
    {
        var verified = await ResolveAsync(
            organizationId, cancellationToken);

        if (verified is null)
        {
            return Forbidden();
        }

        var members = await _db.OrganizationMemberships
            .AsNoTracking()
            .Where(x => x.OrganizationId == organizationId)
            .OrderBy(x => x.User.LastName)
            .ThenBy(x => x.User.FirstName)
            .ThenBy(x => x.UserId)
            .Select(x => new
            {
                userId = x.UserId,
                firstName = x.User.FirstName,
                lastName = x.User.LastName,
                email = x.User.Email,
                role = x.Role.ToString(),
                isActive = x.IsActive,
                createdAtUtc = x.CreatedAtUtc
            })
            .ToListAsync(cancellationToken);

        return Ok(members);
    }

    [HttpPost]
    [RequestSizeLimit(4096)]
    public async Task<IActionResult> AddMember(
        Guid organizationId,
        [FromBody] AddMemberRequest request,
        CancellationToken cancellationToken)
    {
        var verified = await ResolveAsync(
            organizationId, cancellationToken);

        if (verified is null)
        {
            return Forbidden();
        }

        if (request.UserId == Guid.Empty ||
            !TryParseRole(request.Role, out var role))
        {
            return BadRequest();
        }

        await using var transaction =
            await _authorization.AcquireAsync(
                HttpContext,
                verified,
                RequiredPermission,
                cancellationToken);

        if (transaction is null)
        {
            return Forbidden();
        }

        var actorRole = await GetActorRoleAsync(
            verified, cancellationToken);

        if (!CanManageRole(actorRole, role))
        {
            return Forbidden();
        }

        var userExists = await _db.Users
            .AsNoTracking()
            .AnyAsync(x =>
                x.Id == request.UserId &&
                x.IsActive &&
                x.EmailConfirmed,
                cancellationToken);

        if (!userExists)
        {
            return NotFound();
        }

        var existing = await _db.OrganizationMemberships
            .SingleOrDefaultAsync(x =>
                x.OrganizationId == organizationId &&
                x.UserId == request.UserId,
                cancellationToken);

        if (existing is not null)
        {
            if (!CanManageRole(actorRole, existing.Role))
            {
                return Forbidden();
            }

            if (existing.IsActive)
            {
                return Conflict();
            }

            existing.Role = role;
            existing.IsActive = true;
        }
        else
        {
            _db.OrganizationMemberships.Add(
                new OrganizationMembership
                {
                    OrganizationId = organizationId,
                    UserId = request.UserId,
                    Role = role,
                    IsActive = true
                });
        }

        await _db.SaveChangesAsync(cancellationToken);

        if (!await _authorization.TryCommitAsync(
                transaction,
                HttpContext,
                verified,
                RequiredPermission,
                cancellationToken))
        {
            return Forbidden();
        }

        return Ok(new
        {
            userId = request.UserId,
            role = role.ToString(),
            isActive = true
        });
    }

    [HttpPut("{userId:guid}/role")]
    [RequestSizeLimit(4096)]
    public async Task<IActionResult> UpdateRole(
        Guid organizationId,
        Guid userId,
        [FromBody] UpdateMemberRoleRequest request,
        CancellationToken cancellationToken)
    {
        var verified = await ResolveAsync(
            organizationId, cancellationToken);

        if (verified is null)
        {
            return Forbidden();
        }

        if (userId == Guid.Empty ||
            !TryParseRole(request.Role, out var role))
        {
            return BadRequest();
        }

        await using var transaction =
            await _authorization.AcquireAsync(
                HttpContext,
                verified,
                RequiredPermission,
                cancellationToken);

        if (transaction is null)
        {
            return Forbidden();
        }

        var actorRole = await GetActorRoleAsync(
            verified, cancellationToken);

        if (!CanManageRole(actorRole, role))
        {
            return Forbidden();
        }

        var membership = await _db.OrganizationMemberships
            .SingleOrDefaultAsync(x =>
                x.OrganizationId == organizationId &&
                x.UserId == userId &&
                x.IsActive,
                cancellationToken);

        if (membership is null)
        {
            return NotFound();
        }

        if (!CanManageRole(actorRole, membership.Role))
        {
            return Forbidden();
        }

        membership.Role = role;

        await _db.SaveChangesAsync(cancellationToken);

        if (!await _authorization.TryCommitAsync(
                transaction,
                HttpContext,
                verified,
                RequiredPermission,
                cancellationToken))
        {
            return Forbidden();
        }

        return Ok(new
        {
            userId,
            role = role.ToString(),
            isActive = true
        });
    }

    [HttpDelete("{userId:guid}")]
    public async Task<IActionResult> DeactivateMember(
        Guid organizationId,
        Guid userId,
        CancellationToken cancellationToken)
    {
        var verified = await ResolveAsync(
            organizationId, cancellationToken);

        if (verified is null)
        {
            return Forbidden();
        }

        if (userId == Guid.Empty)
        {
            return BadRequest();
        }

        await using var transaction =
            await _authorization.AcquireAsync(
                HttpContext,
                verified,
                RequiredPermission,
                cancellationToken);

        if (transaction is null)
        {
            return Forbidden();
        }

        var actorRole = await GetActorRoleAsync(
            verified, cancellationToken);

        var membership = await _db.OrganizationMemberships
            .SingleOrDefaultAsync(x =>
                x.OrganizationId == organizationId &&
                x.UserId == userId,
                cancellationToken);

        if (membership is null)
        {
            return NotFound();
        }

        if (!CanManageRole(actorRole, membership.Role))
        {
            return Forbidden();
        }

        membership.IsActive = false;

        await _db.SaveChangesAsync(cancellationToken);

        if (!await _authorization.TryCommitAsync(
                transaction,
                HttpContext,
                verified,
                RequiredPermission,
                cancellationToken))
        {
            return Forbidden();
        }

        return NoContent();
    }

    private async Task<OrganizationRole?> GetActorRoleAsync(
        VerifiedOrganizationContext verified,
        CancellationToken cancellationToken)
    {
        return await _db.OrganizationMemberships
            .AsNoTracking()
            .Where(x =>
                x.OrganizationId == verified.OrganizationId &&
                x.UserId == verified.UserId &&
                x.IsActive)
            .Select(x => (OrganizationRole?)x.Role)
            .SingleOrDefaultAsync(cancellationToken);
    }

    private static bool CanManageRole(
        OrganizationRole? actor,
        OrganizationRole target)
    {
        return actor switch
        {
            OrganizationRole.Owner =>
                target is OrganizationRole.Admin or
                    OrganizationRole.Analyst or
                    OrganizationRole.Viewer,

            OrganizationRole.Admin =>
                target is OrganizationRole.Analyst or
                    OrganizationRole.Viewer,

            _ => false
        };
    }

    private static bool TryParseRole(
        string? value,
        out OrganizationRole role)
    {
        role = default;

        switch (value)
        {
            case "Viewer":
                role = OrganizationRole.Viewer;
                return true;

            case "Analyst":
                role = OrganizationRole.Analyst;
                return true;

            case "Admin":
                role = OrganizationRole.Admin;
                return true;

            default:
                return false;
        }
    }

    private async Task<VerifiedOrganizationContext?> ResolveAsync(
        Guid organizationId,
        CancellationToken cancellationToken)
    {
        Response.Headers["Cache-Control"] = "no-store";
        Response.Headers["Pragma"] = "no-cache";

        cancellationToken.ThrowIfCancellationRequested();

        if (!Request.IsHttps)
        {
            return null;
        }

        if (Request.Headers.TryGetValue(
                "Sec-Fetch-Site", out var fetchSite) &&
            (fetchSite.Count != 1 ||
             !string.Equals(
                 fetchSite[0],
                 "same-origin",
                 StringComparison.Ordinal)))
        {
            return null;
        }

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

        if (!await _antiforgery.ValidateAsync(HttpContext))
        {
            return null;
        }

        return verified;
    }

    private IActionResult Forbidden()
    {
        return StatusCode(StatusCodes.Status403Forbidden);
    }

    public sealed record AddMemberRequest(
        Guid UserId,
        string? Role);

    public sealed record UpdateMemberRoleRequest(
        string? Role);
}
