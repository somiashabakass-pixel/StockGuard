using Microsoft.EntityFrameworkCore;
using StockGuard.Infrastructure.Data;

namespace StockGuard.Api.Services.Authorization;

public sealed class AuditResourceAuthorizationService
{
    private readonly StockGuardDbContext _db;
    private readonly OrganizationPermissionService _permissions;

    public AuditResourceAuthorizationService(
        StockGuardDbContext db,
        OrganizationPermissionService permissions)
    {
        _db = db;
        _permissions = permissions;
    }

    public async Task<bool> CanRunAuditAsync(
        VerifiedOrganizationContext context,
        Guid storeId,
        Guid warehouseId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);

        cancellationToken.ThrowIfCancellationRequested();

        if (storeId == Guid.Empty ||
            warehouseId == Guid.Empty)
        {
            return false;
        }

        if (!_permissions.HasPermission(
                context,
                OrganizationPermission.RunAudits))
        {
            return false;
        }

        var organizationId = context.OrganizationId;

        var authorized = await _db.Stores
            .AsNoTracking()
            .AnyAsync(
                store =>
                    store.Id == storeId &&
                    store.OrganizationId == organizationId &&
                    store.IsActive &&
                    store.Organization.IsActive &&
                    _db.Warehouses.Any(
                        warehouse =>
                            warehouse.Id == warehouseId &&
                            warehouse.OrganizationId ==
                                organizationId &&
                            warehouse.IsActive),
                cancellationToken);

        cancellationToken.ThrowIfCancellationRequested();

        return authorized;
    }
}
