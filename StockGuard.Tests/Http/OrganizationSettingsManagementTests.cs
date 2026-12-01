using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using StockGuard.Infrastructure.Data.Entities;
using StockGuard.Tests.Integration;
using Xunit;

namespace StockGuard.Tests.Http;

public sealed class OrganizationSettingsManagementTests
    : IClassFixture<StockGuardApiFactory>
{
    private readonly StockGuardApiFactory _factory;

    public OrganizationSettingsManagementTests(
        StockGuardApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task OwnerCanReadAndUpdateOrganizationSettings()
    {
        _factory.VerifyDatabaseIsolation();

        await using var db = TestDatabase.CreateContext();

        var organization = new Organization
        {
            Name = "Settings Test Organization",
            IsActive = true
        };

        db.Organizations.Add(organization);
        await db.SaveChangesAsync();

        try
        {
            await using var session =
                await AuthenticatedTestSession.CreateAsync(
                    _factory,
                    organization.Id,
                    OrganizationRole.Owner);

            var route =
                $"/api/organizations/{organization.Id:D}/settings";

            using var initial =
                await session.Client.GetAsync(route);

            Assert.Equal(HttpStatusCode.OK, initial.StatusCode);

            var initialBody =
                await initial.Content.ReadFromJsonAsync<JsonElement>();

            Assert.Equal(
                organization.Name,
                initialBody.GetProperty("name").GetString());

            using var missingCsrf =
                await session.Client.PutAsJsonAsync(
                    route,
                    new { name = "Unauthorized Update" });

            Assert.Equal(
                HttpStatusCode.Forbidden,
                missingCsrf.StatusCode);

            await session.RefreshAntiforgeryAsync();

            using var invalid =
                await session.Client.PutAsJsonAsync(
                    route,
                    new { name = "   " });

            Assert.Equal(
                HttpStatusCode.BadRequest,
                invalid.StatusCode);

            using var updated =
                await session.Client.PutAsJsonAsync(
                    route,
                    new { name = " Updated Organization " });

            Assert.Equal(
                HttpStatusCode.OK,
                updated.StatusCode);

            using var readBack =
                await session.Client.GetAsync(route);

            Assert.Equal(
                HttpStatusCode.OK,
                readBack.StatusCode);

            var body =
                await readBack.Content.ReadFromJsonAsync<JsonElement>();

            Assert.Equal(
                "Updated Organization",
                body.GetProperty("name").GetString());

            var persisted = await db.Organizations
                .AsNoTracking()
                .SingleAsync(x => x.Id == organization.Id);

            Assert.Equal(
                "Updated Organization",
                persisted.Name);
        }
        finally
        {
            await db.Organizations
                .Where(x => x.Id == organization.Id)
                .ExecuteDeleteAsync();
        }
    }

    [Theory]
    [InlineData(OrganizationRole.Viewer)]
    [InlineData(OrganizationRole.Analyst)]
    public async Task UnauthorizedRolesCannotManageSettings(
        OrganizationRole role)
    {
        _factory.VerifyDatabaseIsolation();

        await using var db = TestDatabase.CreateContext();

        var organization = new Organization
        {
            Name = "Permission Test Organization",
            IsActive = true
        };

        db.Organizations.Add(organization);
        await db.SaveChangesAsync();

        try
        {
            await using var session =
                await AuthenticatedTestSession.CreateAsync(
                    _factory,
                    organization.Id,
                    role);

            await session.RefreshAntiforgeryAsync();

            var route =
                $"/api/organizations/{organization.Id:D}/settings";

            using var read =
                await session.Client.GetAsync(route);

            Assert.Equal(
                HttpStatusCode.Forbidden,
                read.StatusCode);

            using var update =
                await session.Client.PutAsJsonAsync(
                    route,
                    new { name = "Forbidden Update" });

            Assert.Equal(
                HttpStatusCode.Forbidden,
                update.StatusCode);

            var persisted = await db.Organizations
                .AsNoTracking()
                .SingleAsync(x => x.Id == organization.Id);

            Assert.Equal(
                organization.Name,
                persisted.Name);
        }
        finally
        {
            await db.Organizations
                .Where(x => x.Id == organization.Id)
                .ExecuteDeleteAsync();
        }
    }
}
