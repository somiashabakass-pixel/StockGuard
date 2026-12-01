using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using StockGuard.Api.Controllers;
using StockGuard.Api.Dtos;
using StockGuard.Core.Services;
using StockGuard.Infrastructure.Data;
using StockGuard.Infrastructure.Services;
using Xunit;

namespace StockGuard.Tests.Http;

public class ProductionEndpointTests
{
    private static IWebHostEnvironment CreateEnvironment(
        string environmentName)
    {
        return new TestWebHostEnvironment
        {
            EnvironmentName = environmentName
        };
    }

    private static DbContextOptions<StockGuardDbContext>
        CreateDisconnectedOptions()
    {
        return new DbContextOptionsBuilder<StockGuardDbContext>()
            .Options;
    }

    [Theory]
    [InlineData("compare")]
    [InlineData("save")]
    public async Task Audit_AnonymousRequest_IsBlocked(
        string operation)
    {
        using var factory = new StockGuardApiFactory();

        factory.VerifyDatabaseIsolation();

        using var client = factory.CreateClient(
            new Microsoft.AspNetCore.Mvc.Testing
                .WebApplicationFactoryClientOptions
            {
                BaseAddress = new Uri("https://localhost"),
                AllowAutoRedirect = false,
                HandleCookies = false
            });

        var route = operation == "compare"
            ? AuthenticatedAuditTestSession.CompareRoute
            : AuthenticatedAuditTestSession.SaveRoute;

        using var response = await client.PostAsync(
            route, null);

        Assert.Equal(
            System.Net.HttpStatusCode.Unauthorized,
            response.StatusCode);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Upload_AnonymousRequest_IsBlocked(
        bool legacyRoute)
    {
        using var factory = new StockGuardApiFactory();

        factory.VerifyDatabaseIsolation();

        using var client = factory.CreateClient(
            new Microsoft.AspNetCore.Mvc.Testing
                .WebApplicationFactoryClientOptions
            {
                BaseAddress = new Uri("https://localhost"),
                AllowAutoRedirect = false,
                HandleCookies = false
            });

        var route = legacyRoute
            ? "/api/audits/upload"
            : AuthenticatedAuditTestSession.UploadRoute;

        using var response = await client.PostAsync(
            route, null);

        Assert.Equal(
            legacyRoute
                ? System.Net.HttpStatusCode.NotFound
                : System.Net.HttpStatusCode.Unauthorized,
            response.StatusCode);
    }

    [Fact]
    public async Task History_InsecureRequest_IsBlocked()
    {
        var controller = new AuditHistoryController(
            new AuditHistoryService(
                CreateDisconnectedOptions()),
            null!,
            null!);

        controller.ControllerContext = new ControllerContext
        {
            HttpContext =
                new Microsoft.AspNetCore.Http.DefaultHttpContext()
        };

        var result = await controller.GetHistory(
            Guid.NewGuid());

        Assert.IsType<UnauthorizedResult>(result.Result);
    }

    [Fact]
    public async Task Results_InsecureRequest_IsBlocked()
    {
        var controller = new AuditHistoryController(
            new AuditHistoryService(
                CreateDisconnectedOptions()),
            null!,
            null!);

        controller.ControllerContext = new ControllerContext
        {
            HttpContext =
                new Microsoft.AspNetCore.Http.DefaultHttpContext()
        };

        var result = await controller.GetResults(
            Guid.NewGuid(),
            Guid.NewGuid());

        Assert.IsType<UnauthorizedResult>(result.Result);
    }

    private sealed class TestWebHostEnvironment
        : IWebHostEnvironment
    {
        public string EnvironmentName { get; set; } =
            "Production";

        public string ApplicationName { get; set; } =
            "StockGuard.Api";

        public string ContentRootPath { get; set; } =
            Directory.GetCurrentDirectory();

        public IFileProvider ContentRootFileProvider
            { get; set; } = new NullFileProvider();

        public string WebRootPath { get; set; } =
            Directory.GetCurrentDirectory();

        public IFileProvider WebRootFileProvider
            { get; set; } = new NullFileProvider();
    }
}
