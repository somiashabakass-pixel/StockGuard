using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using StockGuard.Api.Services.Auth;
using StockGuard.Api.Services.Authorization;
using StockGuard.Infrastructure.Data;
using StockGuard.Infrastructure.Data.Entities;

namespace StockGuard.Api.Controllers;

[ApiController]
[Route("api/organizations/{organizationId:guid}/stores")]
[Authorize(Policy = "Organization.ManageIntegrations")]
[ResponseCache(
    NoStore = true,
    Location = ResponseCacheLocation.None)]
public sealed class OrganizationStoresController : ControllerBase
{
    private const OrganizationPermission RequiredPermission =
        OrganizationPermission.ManageIntegrations;

    private readonly StockGuardDbContext _db;
    private readonly OrganizationContextResolver _resolver;
    private readonly OrganizationPermissionService _permissions;
    private readonly AntiforgeryValidationService _antiforgery;
    private readonly OrganizationManagementAuthorizationService _authorization;

    public OrganizationStoresController(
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
    public async Task<IActionResult> GetStores(
        Guid organizationId,
        CancellationToken cancellationToken)
    {
        var verified = await ResolveAsync(
            organizationId, cancellationToken);

        if (verified is null)
        {
            return Forbidden();
        }

        var stores = await _db.Stores
            .AsNoTracking()
            .Where(x => x.OrganizationId == organizationId)
            .OrderBy(x => x.Name)
            .ThenBy(x => x.Id)
            .Select(x => new StoreResponse(
                x.Id,
                x.OrganizationId,
                x.Name,
                x.ShopifyDomain,
                x.IsActive,
                x.CreatedAtUtc))
            .ToListAsync(cancellationToken);

        return Ok(stores);
    }

    [HttpPost]
    [RequestSizeLimit(4096)]
    public async Task<IActionResult> CreateStore(
        Guid organizationId,
        [FromBody] StoreRequest request,
        CancellationToken cancellationToken)
    {
        var verified = await ResolveAsync(
            organizationId, cancellationToken);

        if (verified is null)
        {
            return Forbidden();
        }

        if (!TryNormalize(request, out var name, out var domain))
        {
            return BadRequest(new
            {
                error = "Invalid store name or Shopify domain."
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

        var duplicate = await _db.Stores
            .AnyAsync(x =>
                x.OrganizationId == organizationId &&
                x.ShopifyDomain.ToLower() == domain,
                cancellationToken);

        if (duplicate)
        {
            return Conflict(new
            {
                error = "Shopify domain already exists."
            });
        }

        var store = new Store
        {
            OrganizationId = organizationId,
            Name = name,
            ShopifyDomain = domain,
            IsActive = true
        };

        _db.Stores.Add(store);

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
            ToResponse(store));
    }

    [HttpPut("{storeId:guid}")]
    [RequestSizeLimit(4096)]
    public async Task<IActionResult> UpdateStore(
        Guid organizationId,
        Guid storeId,
        [FromBody] StoreRequest request,
        CancellationToken cancellationToken)
    {
        var verified = await ResolveAsync(
            organizationId, cancellationToken);

        if (verified is null)
        {
            return Forbidden();
        }

        if (storeId == Guid.Empty ||
            !TryNormalize(request, out var name, out var domain))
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

        var store = await _db.Stores
            .SingleOrDefaultAsync(x =>
                x.OrganizationId == organizationId &&
                x.Id == storeId,
                cancellationToken);

        if (store is null)
        {
            return NotFound();
        }

        var duplicate = await _db.Stores
            .AnyAsync(x =>
                x.OrganizationId == organizationId &&
                x.Id != storeId &&
                x.ShopifyDomain.ToLower() == domain,
                cancellationToken);

        if (duplicate)
        {
            return Conflict(new
            {
                error = "Shopify domain already exists."
            });
        }

        store.Name = name;
        store.ShopifyDomain = domain;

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

        return Ok(ToResponse(store));
    }

    [HttpDelete("{storeId:guid}")]
    public Task<IActionResult> DeactivateStore(
        Guid organizationId,
        Guid storeId,
        CancellationToken cancellationToken)
    {
        return SetActiveAsync(
            organizationId,
            storeId,
            false,
            cancellationToken);
    }

    [HttpPost("{storeId:guid}/reactivate")]
    public Task<IActionResult> ReactivateStore(
        Guid organizationId,
        Guid storeId,
        CancellationToken cancellationToken)
    {
        return SetActiveAsync(
            organizationId,
            storeId,
            true,
            cancellationToken);
    }

    private async Task<IActionResult> SetActiveAsync(
        Guid organizationId,
        Guid storeId,
        bool isActive,
        CancellationToken cancellationToken)
    {
        var verified = await ResolveAsync(
            organizationId, cancellationToken);

        if (verified is null)
        {
            return Forbidden();
        }

        if (storeId == Guid.Empty)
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

        var store = await _db.Stores
            .SingleOrDefaultAsync(x =>
                x.OrganizationId == organizationId &&
                x.Id == storeId,
                cancellationToken);

        if (store is null)
        {
            return NotFound();
        }

        store.IsActive = isActive;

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
        StoreRequest request,
        out string name,
        out string domain)
    {
        name = request.Name?.Trim() ?? string.Empty;

        domain = request.ShopifyDomain?
            .Trim()
            .ToLowerInvariant() ?? string.Empty;

        if (name.Length == 0 ||
            name.Length > 200 ||
            name.Any(char.IsControl) ||
            domain.Length == 0 ||
            domain.Length > 255)
        {
            return false;
        }

        return Regex.IsMatch(
            domain,
            @"\A[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?\.myshopify\.com\z",
            RegexOptions.CultureInvariant,
            TimeSpan.FromMilliseconds(100));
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

    private static StoreResponse ToResponse(Store store)
    {
        return new StoreResponse(
            store.Id,
            store.OrganizationId,
            store.Name,
            store.ShopifyDomain,
            store.IsActive,
            store.CreatedAtUtc);
    }

    public sealed record StoreRequest(
        string? Name,
        string? ShopifyDomain);

    public sealed record StoreResponse(
        Guid StoreId,
        Guid OrganizationId,
        string Name,
        string ShopifyDomain,
        bool IsActive,
        DateTime CreatedAtUtc);
}
