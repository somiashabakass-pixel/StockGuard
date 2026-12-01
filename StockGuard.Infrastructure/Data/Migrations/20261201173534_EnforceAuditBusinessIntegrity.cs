using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace StockGuard.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class EnforceAuditBusinessIntegrity : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddCheckConstraint(
                name: "CK_audit_runs_completed_timestamp",
                table: "audit_runs",
                sql: "\"Status\" <> 'Completed' OR\n\"CompletedAtUtc\" IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "CK_audit_runs_nonnegative_counts",
                table: "audit_runs",
                sql: "\"TotalProducts\" >= 0 AND\n\"MatchingProducts\" >= 0 AND\n\"MismatchedProducts\" >= 0 AND\n\"MissingProducts\" >= 0 AND\n\"TotalUnitsDiscrepancy\" >= 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_audit_runs_summary_consistency",
                table: "audit_runs",
                sql: "\"TotalProducts\"::bigint =\n    \"MatchingProducts\"::bigint +\n    \"MismatchedProducts\"::bigint +\n    \"MissingProducts\"::bigint");

            migrationBuilder.AddCheckConstraint(
                name: "CK_audit_runs_timestamp_order",
                table: "audit_runs",
                sql: "\"CompletedAtUtc\" IS NULL OR\n\"CompletedAtUtc\" >= \"StartedAtUtc\"");

            migrationBuilder.AddCheckConstraint(
                name: "CK_audit_results_consistency",
                table: "audit_results",
                sql: "(\n    (\n        \"Status\" = 'Match' AND\n        \"ShopifyQuantity\" IS NOT NULL AND\n        \"WarehouseQuantity\" IS NOT NULL AND\n        \"ShopifyQuantity\" = \"WarehouseQuantity\" AND\n        \"Difference\" IS NOT NULL AND\n        \"Difference\" = 0 AND\n        \"Severity\" = 'None'\n    )\n    OR\n    (\n        \"Status\" = 'Mismatch' AND\n        \"ShopifyQuantity\" IS NOT NULL AND\n        \"WarehouseQuantity\" IS NOT NULL AND\n        \"Difference\" IS NOT NULL AND\n        \"Difference\" <> 0 AND\n        \"Difference\"::bigint =\n            \"ShopifyQuantity\"::bigint -\n            \"WarehouseQuantity\"::bigint AND\n        \"Severity\" IN ('Low', 'Medium', 'High')\n    )\n    OR\n    (\n        \"Status\" = 'Missing from Shopify' AND\n        \"ShopifyQuantity\" IS NULL AND\n        \"WarehouseQuantity\" IS NOT NULL AND\n        \"Difference\" IS NULL AND\n        \"Severity\" = 'Missing'\n    )\n    OR\n    (\n        \"Status\" = 'Missing from Warehouse' AND\n        \"ShopifyQuantity\" IS NOT NULL AND\n        \"WarehouseQuantity\" IS NULL AND\n        \"Difference\" IS NULL AND\n        \"Severity\" = 'Missing'\n    )\n) IS TRUE");

            migrationBuilder.AddCheckConstraint(
                name: "CK_audit_results_nonnegative_quantities",
                table: "audit_results",
                sql: "(\"ShopifyQuantity\" IS NULL OR\n \"ShopifyQuantity\" >= 0) AND\n(\"WarehouseQuantity\" IS NULL OR\n \"WarehouseQuantity\" >= 0)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_audit_results_valid_sku",
                table: "audit_results",
                sql: "\"SKU\" ~ '[^[:space:]]'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_audit_runs_completed_timestamp",
                table: "audit_runs");

            migrationBuilder.DropCheckConstraint(
                name: "CK_audit_runs_nonnegative_counts",
                table: "audit_runs");

            migrationBuilder.DropCheckConstraint(
                name: "CK_audit_runs_summary_consistency",
                table: "audit_runs");

            migrationBuilder.DropCheckConstraint(
                name: "CK_audit_runs_timestamp_order",
                table: "audit_runs");

            migrationBuilder.DropCheckConstraint(
                name: "CK_audit_results_consistency",
                table: "audit_results");

            migrationBuilder.DropCheckConstraint(
                name: "CK_audit_results_nonnegative_quantities",
                table: "audit_results");

            migrationBuilder.DropCheckConstraint(
                name: "CK_audit_results_valid_sku",
                table: "audit_results");
        }
    }
}
