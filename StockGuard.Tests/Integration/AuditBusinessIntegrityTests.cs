using Microsoft.EntityFrameworkCore;
using Npgsql;
using StockGuard.Infrastructure.Data.Entities;
using Xunit;

namespace StockGuard.Tests.Integration;

public sealed class AuditBusinessIntegrityTests
{
    [Theory]
    [InlineData("CK_audit_runs_nonnegative_counts")]
    [InlineData("CK_audit_runs_summary_consistency")]
    [InlineData("CK_audit_runs_timestamp_order")]
    [InlineData("CK_audit_runs_completed_timestamp")]
    [InlineData("CK_audit_results_nonnegative_quantities")]
    [InlineData("CK_audit_results_valid_sku")]
    [InlineData("CK_audit_results_consistency")]
    public async Task InvalidAuditData_IsRejected(
        string constraint)
    {
        await using var context =
            TestDatabase.CreateContext();

        await using var transaction =
            await context.Database.BeginTransactionAsync();

        var organization = new Organization
        {
            Name = $"Integrity-{Guid.NewGuid():N}"
        };

        var store = new Store
        {
            OrganizationId = organization.Id,
            Name = "Integrity Store",
            ShopifyDomain =
                $"{Guid.NewGuid():N}.myshopify.com"
        };

        var warehouse = new Warehouse
        {
            OrganizationId = organization.Id,
            Name = "Integrity Warehouse"
        };

        var now = DateTime.UtcNow;

        var audit = new AuditRun
        {
            OrganizationId = organization.Id,
            StoreId = store.Id,
            WarehouseId = warehouse.Id,
            StartedAtUtc = now,
            CompletedAtUtc = now,
            Status = "Completed",
            TotalProducts = 1,
            MatchingProducts = 1
        };

        var result = new AuditResultEntity
        {
            AuditRunId = audit.Id,
            SKU = "INTEGRITY-001",
            ShopifyQuantity = 10,
            WarehouseQuantity = 10,
            Difference = 0,
            Status = "Match",
            Severity = "None"
        };

        context.Organizations.Add(organization);
        context.Stores.Add(store);
        context.Warehouses.Add(warehouse);
        context.AuditRuns.Add(audit);
        context.AuditResults.Add(result);

        await context.SaveChangesAsync();

        switch (constraint)
        {
            case "CK_audit_runs_nonnegative_counts":
                audit.TotalUnitsDiscrepancy = -1;
                break;

            case "CK_audit_runs_summary_consistency":
                audit.TotalProducts = 2;
                break;

            case "CK_audit_runs_timestamp_order":
                audit.CompletedAtUtc = now.AddMinutes(-1);
                break;

            case "CK_audit_runs_completed_timestamp":
                audit.CompletedAtUtc = null;
                break;

            case "CK_audit_results_nonnegative_quantities":
                result.ShopifyQuantity = -1;
                result.WarehouseQuantity = -1;
                break;

            case "CK_audit_results_valid_sku":
                context.AuditResults.Add(new AuditResultEntity
                {
                    AuditRunId = audit.Id,
                    SKU = "   ",
                    ShopifyQuantity = 10,
                    WarehouseQuantity = 10,
                    Difference = 0,
                    Status = "Match",
                    Severity = "None"
                });
                break;

            case "CK_audit_results_consistency":
                result.Difference = 5;
                break;

            default:
                throw new ArgumentOutOfRangeException(
                    nameof(constraint));
        }

        var exception =
            await Assert.ThrowsAsync<DbUpdateException>(
                async () => await context.SaveChangesAsync());

        var postgresException =
            Assert.IsType<PostgresException>(
                exception.InnerException);

        Assert.Equal(
            PostgresErrorCodes.CheckViolation,
            postgresException.SqlState);

        Assert.Equal(
            constraint,
            postgresException.ConstraintName);
    }
}
