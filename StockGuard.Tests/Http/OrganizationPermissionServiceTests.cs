using Microsoft.Extensions.DependencyInjection;
using StockGuard.Api.Services.Authorization;
using StockGuard.Infrastructure.Data.Entities;
using Xunit;

namespace StockGuard.Tests.Http;

public sealed class OrganizationPermissionServiceTests
    : IClassFixture<StockGuardApiFactory>
{
    private readonly StockGuardApiFactory _factory;

    public OrganizationPermissionServiceTests(
        StockGuardApiFactory factory)
    {
        _factory = factory;
    }

    public static IEnumerable<object[]> PermissionCases()
    {
        var matrix = new[]
        {
            (OrganizationPermission.ViewDashboard, 1),
            (OrganizationPermission.ViewAuditReports, 1),
            (OrganizationPermission.ExportReports, 1),

            (OrganizationPermission.RunAudits, 2),
            (OrganizationPermission.InvestigateDiscrepancies, 2),
            (OrganizationPermission.ManageRecoveryClaims, 2),

            (OrganizationPermission.ConfigureAutomation, 3),
            (OrganizationPermission.ManageIntegrations, 3),
            (OrganizationPermission.ManageWarehouses, 3),
            (OrganizationPermission.ManageTeamMembers, 3),
            (OrganizationPermission.ManageOrganizationSettings, 3),

            (OrganizationPermission.ManageSubscriptions, 4),
            (OrganizationPermission.TransferOwnership, 4),
            (OrganizationPermission.DeleteOrganization, 4)
        };

        var roles = new[]
        {
            (OrganizationRole.Viewer, 1),
            (OrganizationRole.Analyst, 2),
            (OrganizationRole.Admin, 3),
            (OrganizationRole.Owner, 4)
        };

        foreach (var (role, level) in roles)
        {
            foreach (var (permission, minimumLevel) in matrix)
            {
                yield return new object[]
                {
                    role,
                    permission,
                    level >= minimumLevel
                };
            }
        }
    }

    [Theory]
    [MemberData(nameof(PermissionCases))]
    public void DefinedPermission_MatchesApprovedMatrix(
        OrganizationRole role,
        OrganizationPermission permission,
        bool expected)
    {
        var service = new OrganizationPermissionService();

        var context = new VerifiedOrganizationContext(
            Guid.NewGuid(),
            Guid.NewGuid(),
            role);

        Assert.Equal(
            expected,
            service.HasPermission(context, permission));
    }

    public static IEnumerable<object[]> UndefinedPermissionCases()
    {
        var invalidPermissions = new[]
        {
            -1,
            0,
            99,
            int.MaxValue
        };

        foreach (var role in Enum.GetValues<OrganizationRole>())
        {
            foreach (var permission in invalidPermissions)
            {
                yield return new object[]
                {
                    role,
                    permission
                };
            }
        }
    }

    [Theory]
    [MemberData(nameof(UndefinedPermissionCases))]
    public void UndefinedPermission_IsDenied(
        OrganizationRole role,
        int permission)
    {
        var service = new OrganizationPermissionService();

        var context = new VerifiedOrganizationContext(
            Guid.NewGuid(),
            Guid.NewGuid(),
            role);

        Assert.False(
            service.HasPermission(
                context,
                (OrganizationPermission)permission));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(5)]
    [InlineData(int.MaxValue)]
    public void UndefinedRole_IsDenied(
        int invalidRole)
    {
        var role = (OrganizationRole)invalidRole;

        foreach (var permission in
            Enum.GetValues<OrganizationPermission>())
        {
            Assert.False(
                OrganizationPermissionService.IsAllowed(
                    role,
                    permission));
        }
    }

    [Fact]
    public void NullContext_IsRejected()
    {
        var service = new OrganizationPermissionService();

        Assert.Throws<ArgumentNullException>(
            () => service.HasPermission(
                null!,
                OrganizationPermission.ViewDashboard));
    }

    [Fact]
    public void PermissionService_IsRegisteredAsSingleton()
    {
        _factory.VerifyDatabaseIsolation();

        using var firstScope =
            _factory.Services.CreateScope();

        using var secondScope =
            _factory.Services.CreateScope();

        var first = firstScope.ServiceProvider
            .GetRequiredService<OrganizationPermissionService>();

        var second = secondScope.ServiceProvider
            .GetRequiredService<OrganizationPermissionService>();

        Assert.Same(first, second);

        Assert.Equal(
            14,
            Enum.GetValues<OrganizationPermission>().Length);

        Assert.Equal(
            4,
            Enum.GetValues<OrganizationRole>().Length);

        var testedPermissions = PermissionCases()
            .Select(x => (OrganizationPermission)x[1])
            .Distinct()
            .OrderBy(x => x)
            .ToArray();

        Assert.Equal(
            Enum.GetValues<OrganizationPermission>()
                .OrderBy(x => x)
                .ToArray(),
            testedPermissions);
    }
}
