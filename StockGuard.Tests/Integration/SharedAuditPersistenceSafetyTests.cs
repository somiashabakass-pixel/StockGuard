using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using StockGuard.Core.Models;
using StockGuard.Infrastructure.Data;
using StockGuard.Infrastructure.Data.Entities;
using StockGuard.Tests.Http;
using Xunit;

namespace StockGuard.Tests.Integration;

public sealed class SharedAuditPersistenceSafetyTests
    : IClassFixture<StockGuardApiFactory>
{
    private readonly StockGuardApiFactory _factory;

    public SharedAuditPersistenceSafetyTests(
        StockGuardApiFactory factory)
    {
        _factory = factory;
    }

    [Theory]
    [InlineData(EntityState.Added)]
    [InlineData(EntityState.Modified)]
    [InlineData(EntityState.Deleted)]
    public async Task PendingChanges_PreventAuditPersistence(
        EntityState state)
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

        var organization = new Organization
        {
            Name = $"Pending-{Guid.NewGuid():N}"
        };

        db.Entry(organization).State = state;

        var organizationId = Guid.NewGuid();

        var exception =
            await Assert.ThrowsAsync<InvalidOperationException>(
                async () =>
                {
                    await persistence.SaveAuditWithDetailsAsync(
                        organizationId,
                        Guid.NewGuid(),
                        Guid.NewGuid(),
                        DateTime.UtcNow,
                        new List<AuditResult>(),
                        null!);
                });

        Assert.Equal(
            "Audit persistence requires a context without pending changes.",
            exception.Message);

        Assert.Equal(
            state,
            db.Entry(organization).State);

        Assert.Empty(
            db.ChangeTracker.Entries<AuditRun>());

        Assert.Empty(
            db.ChangeTracker.Entries<AuditResultEntity>());

        await using var verification =
            TestDatabase.CreateContext();

        Assert.False(
            await verification.Organizations
                .AnyAsync(x => x.Id == organization.Id));

        Assert.False(
            await verification.AuditRuns
                .AnyAsync(x =>
                    x.OrganizationId == organizationId));
    }
}
