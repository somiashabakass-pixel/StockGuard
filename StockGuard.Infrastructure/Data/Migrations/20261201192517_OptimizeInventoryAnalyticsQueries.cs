using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace StockGuard.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class OptimizeInventoryAnalyticsQueries : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_audit_runs_analytics_latest",
                table: "audit_runs",
                columns: new[] { "OrganizationId", "StoreId", "WarehouseId", "CompletedAtUtc", "Id" },
                descending: new[] { false, false, false, true, true },
                filter: "\"Status\" = 'Completed' AND \"CompletedAtUtc\" IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_audit_runs_analytics_latest",
                table: "audit_runs");
        }
    }
}
