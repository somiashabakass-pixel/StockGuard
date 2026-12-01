using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using StockGuard.Infrastructure.Data.Entities;
using StockGuard.Tests.Integration;
using Xunit;

namespace StockGuard.Tests.Http;

public sealed class OrganizationTeamManagementTests
    : IClassFixture<StockGuardApiFactory>
{
    private readonly StockGuardApiFactory _factory;

    public OrganizationTeamManagementTests(
        StockGuardApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task OwnerCanManageMembersWithoutChangingOwnership()
    {
        _factory.VerifyDatabaseIsolation();

        await using var db = TestDatabase.CreateContext();

        var organization = new Organization
        {
            Name = "Team Management Test"
        };

        var otherOrganization = new Organization
        {
            Name = "Other Team Organization"
        };

        db.Organizations.AddRange(
            organization, otherOrganization);

        await db.SaveChangesAsync();

        try
        {
            await using var owner =
                await AuthenticatedTestSession.CreateAsync(
                    _factory,
                    organization.Id,
                    OrganizationRole.Owner);

            await using var target =
                await AuthenticatedTestSession.CreateAsync(
                    _factory,
                    otherOrganization.Id,
                    OrganizationRole.Viewer);

            try
            {
                await owner.RefreshAntiforgeryAsync();

                var route =
                    $"/api/organizations/{organization.Id:D}/members";

                var memberRoute =
                    $"{route}/{target.UserId:D}";

                using var added =
                    await owner.Client.PostAsJsonAsync(
                        route,
                        new
                        {
                            userId = target.UserId,
                            role = "Viewer"
                        });

                Assert.Equal(
                    HttpStatusCode.OK, added.StatusCode);

                using var duplicate =
                    await owner.Client.PostAsJsonAsync(
                        route,
                        new
                        {
                            userId = target.UserId,
                            role = "Viewer"
                        });

                Assert.Equal(
                    HttpStatusCode.Conflict,
                    duplicate.StatusCode);

                using var listed =
                    await owner.Client.GetAsync(route);

                Assert.Equal(
                    HttpStatusCode.OK, listed.StatusCode);

                var members =
                    await listed.Content
                        .ReadFromJsonAsync<JsonElement>();

                Assert.Contains(
                    members.EnumerateArray(),
                    x => x.GetProperty("userId").GetGuid()
                        == target.UserId);

                using var changed =
                    await owner.Client.PutAsJsonAsync(
                        $"{memberRoute}/role",
                        new { role = "Analyst" });

                Assert.Equal(
                    HttpStatusCode.OK, changed.StatusCode);

                using var ownerDemotion =
                    await owner.Client.PutAsJsonAsync(
                        $"{route}/{owner.UserId:D}/role",
                        new { role = "Viewer" });

                Assert.Equal(
                    HttpStatusCode.Forbidden,
                    ownerDemotion.StatusCode);

                using var ownerRemoval =
                    await owner.Client.DeleteAsync(
                        $"{route}/{owner.UserId:D}");

                Assert.Equal(
                    HttpStatusCode.Forbidden,
                    ownerRemoval.StatusCode);

                using var deactivated =
                    await owner.Client.DeleteAsync(memberRoute);

                Assert.Equal(
                    HttpStatusCode.NoContent,
                    deactivated.StatusCode);

                var persisted = await db.OrganizationMemberships
                    .AsNoTracking()
                    .SingleAsync(x =>
                        x.OrganizationId == organization.Id &&
                        x.UserId == target.UserId);

                Assert.False(persisted.IsActive);

                Assert.Equal(
                    OrganizationRole.Analyst,
                    persisted.Role);

                var original = await db.OrganizationMemberships
                    .AsNoTracking()
                    .SingleAsync(x =>
                        x.OrganizationId == otherOrganization.Id &&
                        x.UserId == target.UserId);

                Assert.True(original.IsActive);

                Assert.Equal(
                    OrganizationRole.Viewer,
                    original.Role);

                var ownerMembership =
                    await db.OrganizationMemberships
                        .AsNoTracking()
                        .SingleAsync(x =>
                            x.OrganizationId == organization.Id &&
                            x.UserId == owner.UserId);

                Assert.True(ownerMembership.IsActive);

                Assert.Equal(
                    OrganizationRole.Owner,
                    ownerMembership.Role);
            }
            finally
            {
                await db.OrganizationMemberships
                    .Where(x =>
                        x.OrganizationId == organization.Id &&
                        x.UserId == target.UserId)
                    .ExecuteDeleteAsync();
            }
        }
        finally
        {
            await db.Organizations
                .Where(x =>
                    x.Id == organization.Id ||
                    x.Id == otherOrganization.Id)
                .ExecuteDeleteAsync();
        }
    }

    [Fact]
    public async Task AdminCannotEscalatePrivilegesOrManageOwners()
    {
        _factory.VerifyDatabaseIsolation();

        await using var db = TestDatabase.CreateContext();

        var organization = new Organization
        {
            Name = "Team Permission Test"
        };

        db.Organizations.Add(organization);
        await db.SaveChangesAsync();

        try
        {
            await using var owner =
                await AuthenticatedTestSession.CreateAsync(
                    _factory,
                    organization.Id,
                    OrganizationRole.Owner);

            await using var admin =
                await AuthenticatedTestSession.CreateAsync(
                    _factory,
                    organization.Id,
                    OrganizationRole.Admin);

            await using var viewer =
                await AuthenticatedTestSession.CreateAsync(
                    _factory,
                    organization.Id,
                    OrganizationRole.Viewer);

            await admin.RefreshAntiforgeryAsync();
            await viewer.RefreshAntiforgeryAsync();

            var route =
                $"/api/organizations/{organization.Id:D}/members";

            using var listed =
                await admin.Client.GetAsync(route);

            Assert.Equal(
                HttpStatusCode.OK, listed.StatusCode);

            using var allowed =
                await admin.Client.PutAsJsonAsync(
                    $"{route}/{viewer.UserId:D}/role",
                    new { role = "Analyst" });

            Assert.Equal(
                HttpStatusCode.OK, allowed.StatusCode);

            using var promotion =
                await admin.Client.PutAsJsonAsync(
                    $"{route}/{viewer.UserId:D}/role",
                    new { role = "Admin" });

            Assert.Equal(
                HttpStatusCode.Forbidden,
                promotion.StatusCode);

            using var ownerDemotion =
                await admin.Client.PutAsJsonAsync(
                    $"{route}/{owner.UserId:D}/role",
                    new { role = "Viewer" });

            Assert.Equal(
                HttpStatusCode.Forbidden,
                ownerDemotion.StatusCode);

            using var ownerRemoval =
                await admin.Client.DeleteAsync(
                    $"{route}/{owner.UserId:D}");

            Assert.Equal(
                HttpStatusCode.Forbidden,
                ownerRemoval.StatusCode);

            using var adminRemoval =
                await admin.Client.DeleteAsync(
                    $"{route}/{admin.UserId:D}");

            Assert.Equal(
                HttpStatusCode.Forbidden,
                adminRemoval.StatusCode);

            using var unauthorized =
                await viewer.Client.GetAsync(route);

            Assert.Equal(
                HttpStatusCode.Forbidden,
                unauthorized.StatusCode);

            var persisted = await db.OrganizationMemberships
                .AsNoTracking()
                .SingleAsync(x =>
                    x.OrganizationId == organization.Id &&
                    x.UserId == viewer.UserId);

            Assert.True(persisted.IsActive);

            Assert.Equal(
                OrganizationRole.Analyst,
                persisted.Role);
        }
        finally
        {
            await db.Organizations
                .Where(x => x.Id == organization.Id)
                .ExecuteDeleteAsync();
        }
    }
}
