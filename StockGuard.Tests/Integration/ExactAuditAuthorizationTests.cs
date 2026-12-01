using System.Data;
using Microsoft.EntityFrameworkCore;
using StockGuard.Infrastructure.Data;
using Xunit;

namespace StockGuard.Tests.Integration;

public sealed class ExactAuditAuthorizationTests
{
    [Theory]
    [InlineData("matching")]
    [InlineData("user")]
    [InlineData("session")]
    [InlineData("organization")]
    [InlineData("store")]
    [InlineData("warehouse")]
    [InlineData("foreign-transaction")]
    [InlineData("ended-transaction")]
    public async Task Authorization_RequiresExactIdentity(
        string scenario)
    {
        await using var db =
            TestDatabase.CreateContext();

        await using var other =
            TestDatabase.CreateContext();

        Assert.Equal(
            "stockguard_test",
            db.Database.GetDbConnection().Database);

        Assert.Equal(
            "stockguard_test",
            other.Database.GetDbConnection().Database);

        var userId = Guid.NewGuid();
        var sessionId = Guid.NewGuid();
        var organizationId = Guid.NewGuid();
        var storeId = Guid.NewGuid();
        var warehouseId = Guid.NewGuid();

        await using var transaction =
            await db.Database.BeginTransactionAsync(
                IsolationLevel.ReadCommitted);

        await using var foreignTransaction =
            await other.Database.BeginTransactionAsync(
                IsolationLevel.ReadCommitted);

        Assert.False(
            db.HasExactAuditAuthorization(
                transaction,
                userId,
                sessionId,
                organizationId,
                storeId,
                warehouseId));

        db.BindAuditAuthorization(
            transaction,
            userId,
            sessionId,
            organizationId,
            storeId,
            warehouseId);

        Assert.True(
            db.HasExactAuditAuthorization(
                transaction,
                userId,
                sessionId,
                organizationId,
                storeId,
                warehouseId));

        if (scenario == "ended-transaction")
        {
            await transaction.RollbackAsync();
        }

        bool authorized =
            db.HasExactAuditAuthorization(
                scenario == "foreign-transaction"
                    ? foreignTransaction : transaction,
                scenario == "user"
                    ? Guid.NewGuid() : userId,
                scenario == "session"
                    ? Guid.NewGuid() : sessionId,
                scenario == "organization"
                    ? Guid.NewGuid() : organizationId,
                scenario == "store"
                    ? Guid.NewGuid() : storeId,
                scenario == "warehouse"
                    ? Guid.NewGuid() : warehouseId);

        Assert.Equal(
            scenario == "matching",
            authorized);

        if (scenario != "ended-transaction")
        {
            Assert.True(
                db.HasExactAuditAuthorization(
                    transaction,
                    userId,
                    sessionId,
                    organizationId,
                    storeId,
                    warehouseId));

            await transaction.RollbackAsync();
        }

        Assert.False(
            db.HasExactAuditAuthorization(
                transaction,
                userId,
                sessionId,
                organizationId,
                storeId,
                warehouseId));

        await foreignTransaction.RollbackAsync();

        await using var next =
            await db.Database.BeginTransactionAsync(
                IsolationLevel.ReadCommitted);

        Assert.False(
            db.HasExactAuditAuthorization(
                next,
                userId,
                sessionId,
                organizationId,
                storeId,
                warehouseId));

        await next.RollbackAsync();
    }
}
