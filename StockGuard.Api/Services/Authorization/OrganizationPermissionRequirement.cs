using Microsoft.AspNetCore.Authorization;

namespace StockGuard.Api.Services.Authorization;

public sealed class OrganizationPermissionRequirement
    : IAuthorizationRequirement
{
    public OrganizationPermission Permission { get; }

    public OrganizationPermissionRequirement(
        OrganizationPermission permission)
    {
        if (!Enum.IsDefined(permission))
        {
            throw new ArgumentOutOfRangeException(
                nameof(permission));
        }

        Permission = permission;
    }
}
