using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using StockGuard.Infrastructure.Data.Entities;
using StockGuard.Tests.Integration;
using Xunit;

namespace StockGuard.Tests.Http;

public sealed class OrganizationResourceManagementTests
    : IClassFixture<StockGuardApiFactory>
{
    private readonly StockGuardApiFactory _factory;

    public OrganizationResourceManagementTests(
        StockGuardApiFactory factory)
    {
        _factory = factory;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AdminCanManageOrganizationResources(
        bool isStore)
    {
        _factory.VerifyDatabaseIsolation();

        await using var db = TestDatabase.CreateContext();

        var organization = new Organization
        {
            Name = "Resource Management Test"
        };

        var foreignOrganization = new Organization
        {
            Name = "Foreign Resource Test"
        };

        db.Organizations.AddRange(
            organization, foreignOrganization);

        await db.SaveChangesAsync();

        try
        {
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

            var resource = isStore ? "stores" : "warehouses";
            var idProperty = isStore ? "storeId" : "warehouseId";

            var route =
                $"/api/organizations/{organization.Id:D}/{resource}";

            var foreignRoute =
                $"/api/organizations/{foreignOrganization.Id:D}/{resource}";

            var domain =
                $"test-{Guid.NewGuid():N}.myshopify.com";

            object Request(string name)
            {
                return isStore
                    ? new { name, shopifyDomain = domain }
                    : new { name };
            }

            using var missingCsrf =
                await admin.Client.PostAsJsonAsync(
                    route, Request("Missing CSRF"));

            Assert.Equal(
                HttpStatusCode.Forbidden,
                missingCsrf.StatusCode);

            await admin.RefreshAntiforgeryAsync();
            await viewer.RefreshAntiforgeryAsync();

            using var invalid =
                await admin.Client.PostAsJsonAsync(
                    route, Request("   "));

            Assert.Equal(
                HttpStatusCode.BadRequest,
                invalid.StatusCode);

            if (isStore)
            {
                using var invalidDomain =
                    await admin.Client.PostAsJsonAsync(
                        route,
                        new
                        {
                            name = "Invalid Domain",
                            shopifyDomain = "example.com"
                        });

                Assert.Equal(
                    HttpStatusCode.BadRequest,
                    invalidDomain.StatusCode);
            }

            using var created =
                await admin.Client.PostAsJsonAsync(
                    route, Request("Original Resource"));

            Assert.Equal(
                HttpStatusCode.Created,
                created.StatusCode);

            var createdBody =
                await created.Content
                    .ReadFromJsonAsync<JsonElement>();

            var resourceId =
                createdBody.GetProperty(idProperty).GetGuid();

            Assert.NotEqual(Guid.Empty, resourceId);

            var itemRoute = $"{route}/{resourceId:D}";

            using var duplicate =
                await admin.Client.PostAsJsonAsync(
                    route, Request("Original Resource"));

            Assert.Equal(
                HttpStatusCode.Conflict,
                duplicate.StatusCode);

            using var updated =
                await admin.Client.PutAsJsonAsync(
                    itemRoute, Request(" Updated Resource "));

            Assert.Equal(
                HttpStatusCode.OK,
                updated.StatusCode);

            using var listed =
                await admin.Client.GetAsync(route);

            Assert.Equal(
                HttpStatusCode.OK,
                listed.StatusCode);

            var resources =
                await listed.Content
                    .ReadFromJsonAsync<JsonElement>();

            var item = Assert.Single(
                resources.EnumerateArray());

            Assert.Equal(
                resourceId,
                item.GetProperty(idProperty).GetGuid());

            Assert.Equal(
                "Updated Resource",
                item.GetProperty("name").GetString());

            Assert.True(
                item.GetProperty("isActive").GetBoolean());

            using var viewerRead =
                await viewer.Client.GetAsync(route);

            Assert.Equal(
                HttpStatusCode.Forbidden,
                viewerRead.StatusCode);

            using var viewerWrite =
                await viewer.Client.DeleteAsync(itemRoute);

            Assert.Equal(
                HttpStatusCode.Forbidden,
                viewerWrite.StatusCode);

            using var foreignRead =
                await admin.Client.GetAsync(foreignRoute);

            Assert.Equal(
                HttpStatusCode.Forbidden,
                foreignRead.StatusCode);

            using var foreignWrite =
                await admin.Client.PostAsJsonAsync(
                    foreignRoute, Request("Foreign Resource"));

            Assert.Equal(
                HttpStatusCode.Forbidden,
                foreignWrite.StatusCode);

            using var deactivated =
                await admin.Client.DeleteAsync(itemRoute);

            Assert.Equal(
                HttpStatusCode.NoContent,
                deactivated.StatusCode);

            if (isStore)
            {
                var stored = await db.Stores
                    .AsNoTracking()
                    .SingleAsync(x =>
                        x.Id == resourceId &&
                        x.OrganizationId == organization.Id);

                Assert.False(stored.IsActive);
            }
            else
            {
                var stored = await db.Warehouses
                    .AsNoTracking()
                    .SingleAsync(x =>
                        x.Id == resourceId &&
                        x.OrganizationId == organization.Id);

                Assert.False(stored.IsActive);
            }

            using var reactivated =
                await admin.Client.PostAsync(
                    $"{itemRoute}/reactivate", null);

            Assert.Equal(
                HttpStatusCode.NoContent,
                reactivated.StatusCode);

            if (isStore)
            {
                var stored = await db.Stores
                    .AsNoTracking()
                    .SingleAsync(x =>
                        x.Id == resourceId &&
                        x.OrganizationId == organization.Id);

                Assert.True(stored.IsActive);
                Assert.Equal("Updated Resource", stored.Name);
                Assert.Equal(domain, stored.ShopifyDomain);
            }
            else
            {
                var stored = await db.Warehouses
                    .AsNoTracking()
                    .SingleAsync(x =>
                        x.Id == resourceId &&
                        x.OrganizationId == organization.Id);

                Assert.True(stored.IsActive);
                Assert.Equal("Updated Resource", stored.Name);
            }
        }
        finally
        {
            await db.Stores
                .Where(x =>
                    x.OrganizationId == organization.Id ||
                    x.OrganizationId == foreignOrganization.Id)
                .ExecuteDeleteAsync();

            await db.Warehouses
                .Where(x =>
                    x.OrganizationId == organization.Id ||
                    x.OrganizationId == foreignOrganization.Id)
                .ExecuteDeleteAsync();

            await db.Organizations
                .Where(x =>
                    x.Id == organization.Id ||
                    x.Id == foreignOrganization.Id)
                .ExecuteDeleteAsync();
        }
    }
}
