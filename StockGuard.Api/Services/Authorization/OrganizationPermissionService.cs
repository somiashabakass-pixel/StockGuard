using StockGuard.Infrastructure.Data.Entities;

namespace StockGuard.Api.Services.Authorization;

public sealed class OrganizationPermissionService
{
    public bool HasPermission(
        VerifiedOrganizationContext context,
        OrganizationPermission permission)
    {
        ArgumentNullException.ThrowIfNull(context);

        return IsAllowed(context.Role, permission);
    }

    internal static bool IsAllowed(
        OrganizationRole role,
        OrganizationPermission permission)
    {
        return role switch
        {
            OrganizationRole.Viewer =>
                IsViewerPermission(permission),

            OrganizationRole.Analyst =>
                IsViewerPermission(permission) ||
                IsAnalystPermission(permission),

            OrganizationRole.Admin =>
                IsViewerPermission(permission) ||
                IsAnalystPermission(permission) ||
                IsAdminPermission(permission),

            OrganizationRole.Owner =>
                IsViewerPermission(permission) ||
                IsAnalystPermission(permission) ||
                IsAdminPermission(permission) ||
                IsOwnerPermission(permission),

            _ => false
        };
    }

    private static bool IsViewerPermission(
        OrganizationPermission permission)
    {
        return permission is
            OrganizationPermission.ViewDashboard or
            OrganizationPermission.ViewAuditReports or
            OrganizationPermission.ExportReports;
    }

    private static bool IsAnalystPermission(
        OrganizationPermission permission)
    {
        return permission is
            OrganizationPermission.RunAudits or
            OrganizationPermission.InvestigateDiscrepancies or
            OrganizationPermission.ManageRecoveryClaims;
    }

    private static bool IsAdminPermission(
        OrganizationPermission permission)
    {
        return permission is
            OrganizationPermission.ConfigureAutomation or
            OrganizationPermission.ManageIntegrations or
            OrganizationPermission.ManageWarehouses or
            OrganizationPermission.ManageTeamMembers or
            OrganizationPermission.ManageOrganizationSettings;
    }

    private static bool IsOwnerPermission(
        OrganizationPermission permission)
    {
        return permission is
            OrganizationPermission.ManageSubscriptions or
            OrganizationPermission.TransferOwnership or
            OrganizationPermission.DeleteOrganization;
    }
}
