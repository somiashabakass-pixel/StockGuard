namespace StockGuard.Api.Services.Authorization;

public enum OrganizationPermission
{
    ViewDashboard = 1,
    ViewAuditReports = 2,
    ExportReports = 3,

    RunAudits = 100,
    InvestigateDiscrepancies = 101,
    ManageRecoveryClaims = 102,

    ConfigureAutomation = 200,
    ManageIntegrations = 201,
    ManageWarehouses = 202,
    ManageTeamMembers = 203,
    ManageOrganizationSettings = 204,

    ManageSubscriptions = 300,
    TransferOwnership = 301,
    DeleteOrganization = 302
}
