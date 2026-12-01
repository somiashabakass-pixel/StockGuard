using Microsoft.AspNetCore.Mvc.Testing;
using StockGuard.Infrastructure.Data;
using StockGuard.Infrastructure.Data.Entities;

namespace StockGuard.Tests.Http;

internal static class AuthenticatedAuditTestSession
{
    public static string CompareRoute =>
        $"/api/organizations/{DevelopmentDataService.OrganizationId:D}/audits/compare";

    public static string SaveRoute =>
        $"/api/organizations/{DevelopmentDataService.OrganizationId:D}/stores/{DevelopmentDataService.StoreId:D}/warehouses/{DevelopmentDataService.WarehouseId:D}/audits/save";

    public static string UploadRoute =>
        $"/api/organizations/{DevelopmentDataService.OrganizationId:D}/stores/{DevelopmentDataService.StoreId:D}/warehouses/{DevelopmentDataService.WarehouseId:D}/audits/upload";

    public static async Task<AuthenticatedTestSession> CreateAsync(
        StockGuardApiFactory factory,
        WebApplicationFactory<Program>? clientFactory = null,
        OrganizationRole role = OrganizationRole.Owner)
    {
        factory.VerifyDatabaseIsolation();

        await HttpTestData.InitializeAsync();

        var session = await AuthenticatedTestSession.CreateAsync(
            factory,
            DevelopmentDataService.OrganizationId,
            role,
            clientFactory);

        try
        {
            await session.RefreshAntiforgeryAsync();

            return session;
        }
        catch
        {
            await session.DisposeAsync();
            throw;
        }
    }
}
