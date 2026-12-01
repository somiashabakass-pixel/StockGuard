using System.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using StockGuard.Core.Models;
using StockGuard.Infrastructure.Data;
using StockGuard.Tests.Http;
using Xunit;

namespace StockGuard.Tests.Integration;

public sealed class AuditAuthorizationBindingTests
    : IClassFixture<StockGuardApiFactory>
{
    private readonly StockGuardApiFactory _factory;

    public AuditAuthorizationBindingTests(
        StockGuardApiFactory factory)
    {
        _factory = factory;
    }

    [Theory]
    [InlineData("save", "unbound")]
    [InlineData("replay", "unbound")]
    [InlineData("retrieve", "unbound")]
    [InlineData("save", "organization")]
    [InlineData("replay", "organization")]
    [InlineData("retrieve", "organization")]
    [InlineData("save", "store")]
    [InlineData("replay", "store")]
    [InlineData("save", "warehouse")]
    [InlineData("replay", "warehouse")]
    [InlineData("save", "stale")]
    [InlineData("retrieve", "stale")]
    public async Task InvalidAuthorization_RejectsPersistence(
        string operation,
        string scenario)
    {
        _factory.VerifyDatabaseIsolation();

        await using var scope =
            _factory.Services.CreateAsyncScope();

        var db = scope.ServiceProvider
            .GetRequiredService<StockGuardDbContext>();

        var persistence = scope.ServiceProvider
            .GetRequiredService<AuditPersistenceService>();

        Assert.Equal(
            "stockguard_test",
            db.Database.GetDbConnection().Database);

        var userId = Guid.NewGuid();
        var sessionId = Guid.NewGuid();
        var organizationId = Guid.NewGuid();
        var storeId = Guid.NewGuid();
        var warehouseId = Guid.NewGuid();
        var auditId = Guid.NewGuid();

        if (scenario == "stale")
        {
            await using var previous =
                await db.Database.BeginTransactionAsync(
                    IsolationLevel.ReadCommitted);

            db.BindAuditAuthorization(
                previous,
                userId,
                sessionId,
                organizationId,
                storeId,
                warehouseId);

            Assert.True(
                db.HasAuditAuthorization(
                    organizationId,
                    storeId,
                    warehouseId));

            await previous.RollbackAsync();
        }

        await using var transaction =
            await db.Database.BeginTransactionAsync(
                IsolationLevel.ReadCommitted);

        if (scenario != "unbound" &&
            scenario != "stale")
        {
            db.BindAuditAuthorization(
                transaction,
                userId,
                sessionId,
                scenario == "organization"
                    ? Guid.NewGuid()
                    : organizationId,
                scenario == "store"
                    ? Guid.NewGuid()
                    : storeId,
                scenario == "warehouse"
                    ? Guid.NewGuid()
                    : warehouseId);
        }

        Assert.False(
            db.HasAuditAuthorization(
                organizationId,
                storeId,
                warehouseId));

        var exception =
            await Assert.ThrowsAsync<InvalidOperationException>(
                async () =>
                {
                    switch (operation)
                    {
                        case "save":
                            await persistence.SaveAuditWithDetailsAsync(
                                organizationId,
                                storeId,
                                warehouseId,
                                DateTime.UtcNow,
                                new List<AuditResult>(),
                                null!);
                            break;

                        case "replay":
                            await persistence.TryGetExistingAuditAsync(
                                organizationId,
                                storeId,
                                warehouseId,
                                Guid.NewGuid().ToString("N"),
                                new string('A', 64));
                            break;

                        case "retrieve":
                            await persistence.GetPersistedAuditAsync(
                                organizationId,
                                auditId);
                            break;

                        default:
                            throw new ArgumentOutOfRangeException(
                                nameof(operation));
                    }
                });

        Assert.Equal(
            "Shared audit persistence requires matching authorization.",
            exception.Message);

        Assert.Empty(db.ChangeTracker.Entries());

        Assert.Same(
            transaction,
            db.Database.CurrentTransaction);

        await transaction.RollbackAsync();

        await using var verification =
            TestDatabase.CreateContext();

        Assert.Equal(
            "stockguard_test",
            verification.Database.GetDbConnection().Database);

        Assert.False(
            await verification.AuditRuns.AnyAsync(
                x => x.OrganizationId == organizationId));
    }
}
