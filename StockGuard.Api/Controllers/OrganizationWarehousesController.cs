using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using StockGuard.Api.Services.Auth;
using StockGuard.Api.Services.Authorization;
using StockGuard.Infrastructure.Data;
using StockGuard.Infrastructure.Data.Entities;

namespace StockGuard.Api.Controllers;

[ApiController]
[Route("api/organizations/{organizationId:guid}/warehouses")]
[Authorize(Policy = "Organization.ManageWarehouses")]
[ResponseCache(
    NoStore = true,
    Location = ResponseCacheLocation.None)]
public sealed class OrganizationWarehousesController : ControllerBase
{
    private const OrganizationPermission RequiredPermission =
        OrganizationPermission.ManageWarehouses;

    private readonly StockGuardDbContext _db;
    private readonly OrganizationContextResolver _resolver;
    private readonly OrganizationPermissionService _permissions;
    private readonly AntiforgeryValidationService _antiforgery;
    private readonly OrganizationManagementAuthorizationService _authorization;

    public OrganizationWarehousesController(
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
    public async Task<IActionResult> GetWarehouses(
        Guid organizationId,
        CancellationToken cancellationToken)
    {
        var verified = await ResolveAsync(
            organizationId, cancellationToken);

        if (verified is null)
        {
            return Forbidden();
        }

        var warehouses = await _db.Warehouses
            .AsNoTracking()
            .Where(x => x.OrganizationId == organizationId)
            .OrderBy(x => x.Name)
            .ThenBy(x => x.Id)
            .Select(x => new WarehouseResponse(
                x.Id,
                x.OrganizationId,
                x.Name,
                x.IsActive,
                x.CreatedAtUtc))
            .ToListAsync(cancellationToken);

        return Ok(warehouses);
    }

    [HttpPost]
    [RequestSizeLimit(4096)]
    public async Task<IActionResult> CreateWarehouse(
        Guid organizationId,
        [FromBody] WarehouseRequest request,
        CancellationToken cancellationToken)
    {
        var verified = await ResolveAsync(
            organizationId, cancellationToken);

        if (verified is null)
        {
            return Forbidden();
        }

        if (!TryNormalize(request, out var name))
        {
            return BadRequest(new
            {
                error = "Invalid warehouse name."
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
            return Forbidden();
        }

        var duplicate = await _db.Warehouses
            .AnyAsync(x =>
                x.OrganizationId == organizationId &&
                x.Name == name,
                cancellationToken);

        if (duplicate)
        {
            return Conflict(new
            {
                error = "Warehouse name already exists."
            });
        }

        var warehouse = new Warehouse
        {
            OrganizationId = organizationId,
            Name = name,
            IsActive = true
        };

        _db.Warehouses.Add(warehouse);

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

        return StatusCode(
            StatusCodes.Status201Created,
            ToResponse(warehouse));
    }

    [HttpPut("{warehouseId:guid}")]
    [RequestSizeLimit(4096)]
    public async Task<IActionResult> UpdateWarehouse(
        Guid organizationId,
        Guid warehouseId,
        [FromBody] WarehouseRequest request,
        CancellationToken cancellationToken)
    {
        var verified = await ResolveAsync(
            organizationId, cancellationToken);

        if (verified is null)
        {
            return Forbidden();
        }

        if (warehouseId == Guid.Empty ||
            !TryNormalize(request, out var name))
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

        var warehouse = await _db.Warehouses
            .SingleOrDefaultAsync(x =>
                x.OrganizationId == organizationId &&
                x.Id == warehouseId,
                cancellationToken);

        if (warehouse is null)
        {
            return NotFound();
        }

        var duplicate = await _db.Warehouses
            .AnyAsync(x =>
                x.OrganizationId == organizationId &&
                x.Id != warehouseId &&
                x.Name == name,
                cancellationToken);

        if (duplicate)
        {
            return Conflict(new
            {
                error = "Warehouse name already exists."
            });
        }

        warehouse.Name = name;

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

        return Ok(ToResponse(warehouse));
    }

    [HttpDelete("{warehouseId:guid}")]
    public Task<IActionResult> DeactivateWarehouse(
        Guid organizationId,
        Guid warehouseId,
        CancellationToken cancellationToken)
    {
        return SetActiveAsync(
            organizationId,
            warehouseId,
            false,
            cancellationToken);
    }

    [HttpPost("{warehouseId:guid}/reactivate")]
    public Task<IActionResult> ReactivateWarehouse(
        Guid organizationId,
        Guid warehouseId,
        CancellationToken cancellationToken)
    {
        return SetActiveAsync(
            organizationId,
            warehouseId,
            true,
            cancellationToken);
    }

    private async Task<IActionResult> SetActiveAsync(
        Guid organizationId,
        Guid warehouseId,
        bool isActive,
        CancellationToken cancellationToken)
    {
        var verified = await ResolveAsync(
            organizationId, cancellationToken);

        if (verified is null)
        {
            return Forbidden();
        }

        if (warehouseId == Guid.Empty)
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

        var warehouse = await _db.Warehouses
            .SingleOrDefaultAsync(x =>
                x.OrganizationId == organizationId &&
                x.Id == warehouseId,
                cancellationToken);

        if (warehouse is null)
        {
            return NotFound();
        }

        warehouse.IsActive = isActive;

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

    private static bool TryNormalize(
        WarehouseRequest request,
        out string name)
    {
        name = request.Name?.Trim() ?? string.Empty;

        return name.Length > 0 &&
            name.Length <= 200 &&
            !name.Any(char.IsControl);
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

    private static WarehouseResponse ToResponse(Warehouse warehouse)
    {
        return new WarehouseResponse(
            warehouse.Id,
            warehouse.OrganizationId,
            warehouse.Name,
            warehouse.IsActive,
            warehouse.CreatedAtUtc);
    }

    public sealed record WarehouseRequest(string? Name);

    public sealed record WarehouseResponse(
        Guid WarehouseId,
        Guid OrganizationId,
        string Name,
        bool IsActive,
        DateTime CreatedAtUtc);
}
