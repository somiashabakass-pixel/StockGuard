using Microsoft.EntityFrameworkCore;
using StockGuard.Infrastructure.Data;
using StockGuard.Infrastructure.Data.Entities;

namespace StockGuard.Api.Services.Authorization;

public sealed class OrganizationMembershipService
{
    private readonly StockGuardDbContext _dbContext;

    public OrganizationMembershipService(
        StockGuardDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<OrganizationRole?> GetActiveRoleAsync(
        Guid userId,
        Guid organizationId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (userId == Guid.Empty ||
            organizationId == Guid.Empty)
        {
            return null;
        }

        var role = await _dbContext.OrganizationMemberships
            .AsNoTracking()
            .Where(membership =>
                membership.UserId == userId &&
                membership.OrganizationId == organizationId &&
                membership.IsActive &&
                membership.User.IsActive &&
                membership.User.EmailConfirmed &&
                membership.Organization.IsActive)
            .Select(membership =>
                (OrganizationRole?)membership.Role)
            .SingleOrDefaultAsync(cancellationToken);

        if (!role.HasValue)
        {
            return null;
        }

        return role.Value switch
        {
            OrganizationRole.Viewer => role,
            OrganizationRole.Analyst => role,
            OrganizationRole.Admin => role,
            OrganizationRole.Owner => role,
            _ => null
        };
    }

    public async Task<IReadOnlyList<OrganizationMembershipSummary>>
        GetActiveOrganizationsAsync(
            Guid userId,
            CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (userId == Guid.Empty)
        {
            return Array.Empty<OrganizationMembershipSummary>();
        }

        return await _dbContext.OrganizationMemberships
            .AsNoTracking()
            .Where(membership =>
                membership.UserId == userId &&
                membership.IsActive &&
                membership.User.IsActive &&
                membership.User.EmailConfirmed &&
                membership.Organization.IsActive)
            .OrderBy(membership => membership.Organization.Name)
            .ThenBy(membership => membership.OrganizationId)
            .Select(membership =>
                new OrganizationMembershipSummary(
                    membership.OrganizationId,
                    membership.Organization.Name,
                    membership.Role))
            .ToListAsync(cancellationToken);
    }
}
