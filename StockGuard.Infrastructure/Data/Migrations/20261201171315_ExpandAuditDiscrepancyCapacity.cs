using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace StockGuard.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class ExpandAuditDiscrepancyCapacity : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<long>(
                name: "TotalUnitsDiscrepancy",
                table: "audit_runs",
                type: "bigint",
                nullable: false,
                oldClrType: typeof(int),
                oldType: "integer");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<int>(
                name: "TotalUnitsDiscrepancy",
                table: "audit_runs",
                type: "integer",
                nullable: false,
                oldClrType: typeof(long),
                oldType: "bigint");
        }
    }
}
