using System.Data;
using Microsoft.EntityFrameworkCore;
using StockGuard.Infrastructure.Data;
using Xunit;

namespace StockGuard.Tests.Integration;

public sealed class AuditAuthorizationLifecycleTests
{
    [Theory]
    [InlineData("commit")]
    [InlineData("rollback")]
    [InlineData("dispose")]
    public async Task EndedTransaction_InvalidatesAuthorization(
        string operation)
    {
        await using var db = TestDatabase.CreateContext();

        Assert.Equal(
            "stockguard_test",
            db.Database.GetDbConnection().Database);

        var userId = Guid.NewGuid();
        var sessionId = Guid.NewGuid();
        var organizationId = Guid.NewGuid();
        var storeId = Guid.NewGuid();
        var warehouseId = Guid.NewGuid();

        await using (var transaction =
            await db.Database.BeginTransactionAsync(
                IsolationLevel.ReadCommitted))
        {
            db.BindAuditAuthorization(
                transaction,
                userId,
                sessionId,
                organizationId,
                storeId,
                warehouseId);

            Assert.True(
                db.HasAuditAuthorization(organizationId));

            Assert.True(
                db.HasAuditAuthorization(
                    organizationId,
                    storeId,
                    warehouseId));

            if (operation == "commit")
            {
                await transaction.CommitAsync();
            }
            else if (operation == "rollback")
            {
                await transaction.RollbackAsync();
            }

            if (operation != "dispose")
            {
                Assert.False(
                    db.HasAuditAuthorization(organizationId));
            }
        }

        Assert.Null(db.Database.CurrentTransaction);

        Assert.False(
            db.HasAuditAuthorization(organizationId));

        Assert.False(
            db.HasAuditAuthorization(
                organizationId,
                storeId,
                warehouseId));

        await using var next =
            await db.Database.BeginTransactionAsync(
                IsolationLevel.ReadCommitted);

        Assert.False(
            db.HasAuditAuthorization(organizationId));

        Assert.False(
            db.HasAuditAuthorization(
                organizationId,
                storeId,
                warehouseId));

        db.BindAuditAuthorization(
            next,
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

        await next.RollbackAsync();
    }

    [Theory]
    [InlineData("user")]
    [InlineData("session")]
    [InlineData("organization")]
    [InlineData("store")]
    [InlineData("warehouse")]
    public async Task EmptyIdentifier_RejectsAuthorization(
        string invalidIdentifier)
    {
        await using var db = TestDatabase.CreateContext();

        Assert.Equal(
            "stockguard_test",
            db.Database.GetDbConnection().Database);

        await using var transaction =
            await db.Database.BeginTransactionAsync(
                IsolationLevel.ReadCommitted);

        var organizationId = Guid.NewGuid();
        var storeId = Guid.NewGuid();
        var warehouseId = Guid.NewGuid();

        var exception =
            Assert.Throws<InvalidOperationException>(() =>
                db.BindAuditAuthorization(
                    transaction,
                    invalidIdentifier == "user"
                        ? Guid.Empty : Guid.NewGuid(),
                    invalidIdentifier == "session"
                        ? Guid.Empty : Guid.NewGuid(),
                    invalidIdentifier == "organization"
                        ? Guid.Empty : organizationId,
                    invalidIdentifier == "store"
                        ? Guid.Empty : storeId,
                    invalidIdentifier == "warehouse"
                        ? Guid.Empty : warehouseId));

        Assert.Equal(
            "Invalid audit transaction authorization.",
            exception.Message);

        Assert.False(
            db.HasAuditAuthorization(organizationId));

        Assert.False(
            db.HasAuditAuthorization(
                organizationId,
                storeId,
                warehouseId));

        await transaction.RollbackAsync();
    }

    [Fact]
    public async Task DuplicateBinding_CannotReplaceAuthorization()
    {
        await using var db = TestDatabase.CreateContext();

        Assert.Equal(
            "stockguard_test",
            db.Database.GetDbConnection().Database);

        await using var transaction =
            await db.Database.BeginTransactionAsync(
                IsolationLevel.ReadCommitted);

        var organizationId = Guid.NewGuid();
        var storeId = Guid.NewGuid();
        var warehouseId = Guid.NewGuid();
        var otherOrganizationId = Guid.NewGuid();

        db.BindAuditAuthorization(
            transaction,
            Guid.NewGuid(),
            Guid.NewGuid(),
            organizationId,
            storeId,
            warehouseId);

        var exception =
            Assert.Throws<InvalidOperationException>(() =>
                db.BindAuditAuthorization(
                    transaction,
                    Guid.NewGuid(),
                    Guid.NewGuid(),
                    otherOrganizationId,
                    Guid.NewGuid(),
                    Guid.NewGuid()));

        Assert.Equal(
            "Audit transaction authorization is already bound.",
            exception.Message);

        Assert.True(
            db.HasAuditAuthorization(
                organizationId,
                storeId,
                warehouseId));

        Assert.False(
            db.HasAuditAuthorization(otherOrganizationId));

        await transaction.RollbackAsync();
    }

    [Fact]
    public async Task ForeignTransaction_CannotBindAuthorization()
    {
        await using var first = TestDatabase.CreateContext();
        await using var second = TestDatabase.CreateContext();

        Assert.Equal(
            "stockguard_test",
            first.Database.GetDbConnection().Database);

        Assert.Equal(
            "stockguard_test",
            second.Database.GetDbConnection().Database);

        await using var firstTransaction =
            await first.Database.BeginTransactionAsync(
                IsolationLevel.ReadCommitted);

        await using var secondTransaction =
            await second.Database.BeginTransactionAsync(
                IsolationLevel.ReadCommitted);

        var organizationId = Guid.NewGuid();
        var storeId = Guid.NewGuid();
        var warehouseId = Guid.NewGuid();

        var exception =
            Assert.Throws<InvalidOperationException>(() =>
                second.BindAuditAuthorization(
                    firstTransaction,
                    Guid.NewGuid(),
                    Guid.NewGuid(),
                    organizationId,
                    storeId,
                    warehouseId));

        Assert.Equal(
            "Invalid audit transaction authorization.",
            exception.Message);

        Assert.False(
            second.HasAuditAuthorization(organizationId));

        Assert.Same(
            secondTransaction,
            second.Database.CurrentTransaction);

        await secondTransaction.RollbackAsync();
        await firstTransaction.RollbackAsync();
    }
}
