using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using StockGuard.Api.Services.Authorization;
using StockGuard.Infrastructure.Data.Entities;
using StockGuard.Tests.Integration;
using Xunit;

namespace StockGuard.Tests.Http;

public sealed class AuditRequestContextCleanupTests
    : IClassFixture<StockGuardApiFactory>
{
    private readonly StockGuardApiFactory _factory;

    public AuditRequestContextCleanupTests(
        StockGuardApiFactory factory)
    {
        _factory = factory;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task VerifiedContext_IsRemovedAfterExecution(
        bool throwException)
    {
        _factory.VerifyDatabaseIsolation();

        var observation = new ContextCleanupObservation();

        using var probeFactory =
            _factory.WithWebHostBuilder(builder =>
            {
                builder.ConfigureTestServices(services =>
                {
                    services.AddSingleton(observation);

                    services.AddSingleton<
                        IStartupFilter,
                        ContextCleanupStartupFilter>();

                    services.AddControllers()
                        .AddApplicationPart(
                            typeof(ContextCleanupProbeController)
                                .Assembly);
                });
            });

        await using var db = TestDatabase.CreateContext();

        Assert.Equal(
            "stockguard_test",
            db.Database.GetDbConnection().Database);

        var organization = new Organization
        {
            Name = $"Context-Cleanup-{Guid.NewGuid():N}"
        };

        db.Organizations.Add(organization);
        await db.SaveChangesAsync();

        try
        {
            await using var session =
                await AuthenticatedTestSession.CreateAsync(
                    _factory,
                    organization.Id,
                    OrganizationRole.Owner,
                    probeFactory);

            await session.RefreshAntiforgeryAsync();

            var route =
                $"/api/test-only/context-cleanup/{organization.Id:D}/{throwException.ToString().ToLowerInvariant()}";

            using var response =
                await session.Client.PostAsync(route, null);

            Assert.Equal(
                throwException
                    ? HttpStatusCode.InternalServerError
                    : HttpStatusCode.OK,
                response.StatusCode);

            var cleaned = await observation.CleanupCompleted.Task
                .WaitAsync(TimeSpan.FromSeconds(10));

            Assert.True(observation.ActionReached);
            Assert.Equal(session.UserId, observation.UserId);
            Assert.Equal(session.SessionId, observation.SessionId);
            Assert.Equal(organization.Id, observation.OrganizationId);
            Assert.Equal(throwException, observation.ExceptionTriggered);
            Assert.True(cleaned);
        }
        finally
        {
            await using var cleanup =
                TestDatabase.CreateContext();

            Assert.Equal(
                "stockguard_test",
                cleanup.Database.GetDbConnection().Database);

            await cleanup.Organizations
                .Where(x => x.Id == organization.Id)
                .ExecuteDeleteAsync();
        }
    }
}

public sealed class ContextCleanupObservation
{
    public bool ActionReached { get; set; }

    public Guid UserId { get; set; }

    public Guid? SessionId { get; set; }

    public Guid OrganizationId { get; set; }

    public bool ExceptionTriggered { get; set; }

    public TaskCompletionSource<bool> CleanupCompleted { get; }
        = new(TaskCreationOptions.RunContinuationsAsynchronously);
}

public sealed class ContextCleanupStartupFilter
    : IStartupFilter
{
    private readonly ContextCleanupObservation _observation;

    public ContextCleanupStartupFilter(
        ContextCleanupObservation observation)
    {
        _observation = observation;
    }

    public Action<IApplicationBuilder> Configure(
        Action<IApplicationBuilder> next)
    {
        return app =>
        {
            app.Use(async (context, downstream) =>
            {
                if (!context.Request.Path.StartsWithSegments(
                    "/api/test-only/context-cleanup"))
                {
                    await downstream(context);
                    return;
                }

                try
                {
                    await downstream(context);
                }
                finally
                {
                    _observation.CleanupCompleted.TrySetResult(
                        AuditRequestSecurityFilter
                            .GetVerifiedContext(context) is null);
                }
            });

            next(app);
        };
    }
}

[ApiController]
[Route("api/test-only/context-cleanup/{organizationId:guid}")]
[Authorize(Policy = "Organization.RunAudits")]
[ServiceFilter(typeof(AuditRequestSecurityFilter))]
public sealed class ContextCleanupProbeController
    : ControllerBase
{
    [HttpPost("{throwException:bool}")]
    public IActionResult Execute(
        Guid organizationId,
        bool throwException,
        [FromServices] ContextCleanupObservation observation)
    {
        var verified =
            AuditRequestSecurityFilter.GetVerifiedContext(HttpContext)
            ?? throw new InvalidOperationException(
                "Verified request context is missing.");

        observation.ActionReached = true;
        observation.UserId = verified.UserId;
        observation.SessionId = verified.SessionId;
        observation.OrganizationId = verified.OrganizationId;

        if (throwException)
        {
            observation.ExceptionTriggered = true;

            throw new InvalidOperationException(
                "Intentional context cleanup test exception.");
        }

        return Ok();
    }
}
