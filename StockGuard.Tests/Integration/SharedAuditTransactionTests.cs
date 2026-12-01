using System.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using StockGuard.Core.Models;
using StockGuard.Infrastructure.Data;
using StockGuard.Tests.Http;
using Xunit;

namespace StockGuard.Tests.Integration;

public sealed class SharedAuditTransactionTests
    : IClassFixture<StockGuardApiFactory>
{
    private readonly StockGuardApiFactory _factory;

    public SharedAuditTransactionTests(
        StockGuardApiFactory factory)
    {
        _factory = factory;
    }

    [Theory]
    [InlineData("save", false)]
    [InlineData("replay", false)]
    [InlineData("retrieve", false)]
    [InlineData("save", true)]
    [InlineData("replay", true)]
    [InlineData("retrieve", true)]
    public async Task InvalidTransaction_RejectsPersistence(
        string operation,
        bool wrongIsolation)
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

        var organizationId = Guid.NewGuid();
        var storeId = Guid.NewGuid();
        var warehouseId = Guid.NewGuid();
        var auditId = Guid.NewGuid();

        await using var transaction = wrongIsolation
            ? await db.Database.BeginTransactionAsync(
                IsolationLevel.RepeatableRead)
            : null;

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
            wrongIsolation
                ? "Shared audit persistence requires ReadCommitted isolation."
                : "Shared audit persistence requires an active transaction.",
            exception.Message);

        Assert.False(db.ChangeTracker.HasChanges());

        Assert.Empty(db.ChangeTracker.Entries());

        if (transaction is not null)
        {
            Assert.Same(
                transaction,
                db.Database.CurrentTransaction);

            await transaction.RollbackAsync();
        }
        else
        {
            Assert.Null(db.Database.CurrentTransaction);
        }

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
