using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace StockGuard.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddFinancialIntelligenceFoundation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_audit_runs_OrganizationId_StoreId",
                table: "audit_runs");

            migrationBuilder.AddUniqueConstraint(
                name: "AK_audit_runs_OrganizationId_StoreId_WarehouseId_Id",
                table: "audit_runs",
                columns: new[] { "OrganizationId", "StoreId", "WarehouseId", "Id" });

            migrationBuilder.AddUniqueConstraint(
                name: "AK_audit_results_AuditRunId_SKU_Id",
                table: "audit_results",
                columns: new[] { "AuditRunId", "SKU", "Id" });

            migrationBuilder.CreateTable(
                name: "financial_loss_cases",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OrganizationId = table.Column<Guid>(type: "uuid", nullable: false),
                    StoreId = table.Column<Guid>(type: "uuid", nullable: false),
                    WarehouseId = table.Column<Guid>(type: "uuid", nullable: false),
                    SKU = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    IncidentKey = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    CurrencyCode = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    Status = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    PotentialLossAmount = table.Column<decimal>(type: "numeric(28,6)", precision: 28, scale: 6, nullable: true),
                    ConfirmedLossAmount = table.Column<decimal>(type: "numeric(28,6)", precision: 28, scale: 6, nullable: true),
                    RecoverableAmount = table.Column<decimal>(type: "numeric(28,6)", precision: 28, scale: 6, nullable: true),
                    ConfirmationReference = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    ConfirmedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    ConfirmedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    FirstObservedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    LastObservedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ClosedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_financial_loss_cases", x => x.Id);
                    table.UniqueConstraint("AK_financial_loss_cases_OrganizationId_CurrencyCode_Id", x => new { x.OrganizationId, x.CurrencyCode, x.Id });
                    table.UniqueConstraint("AK_financial_loss_cases_OrganizationId_StoreId_WarehouseId_SKU~", x => new { x.OrganizationId, x.StoreId, x.WarehouseId, x.SKU, x.CurrencyCode, x.Id });
                    table.CheckConstraint("CK_financial_loss_cases_amounts", "(\"PotentialLossAmount\" IS NULL OR\n (\"PotentialLossAmount\" >= 0 AND\n  \"PotentialLossAmount\" <> 'NaN'::numeric))\nAND\n(\"ConfirmedLossAmount\" IS NULL OR\n (\"ConfirmedLossAmount\" >= 0 AND\n  \"ConfirmedLossAmount\" <> 'NaN'::numeric))\nAND\n(\"RecoverableAmount\" IS NULL OR\n (\"RecoverableAmount\" >= 0 AND\n  \"RecoverableAmount\" <> 'NaN'::numeric))");
                    table.CheckConstraint("CK_financial_loss_cases_confirmation", "(\n    (\n        \"ConfirmedLossAmount\" IS NULL AND\n        \"ConfirmedAtUtc\" IS NULL AND\n        \"ConfirmedByUserId\" IS NULL\n    )\n    OR\n    (\n        \"ConfirmedLossAmount\" IS NOT NULL AND\n        \"ConfirmedAtUtc\" IS NOT NULL AND\n        \"ConfirmedByUserId\" IS NOT NULL AND\n        \"ConfirmationReference\" IS NOT NULL AND\n        \"ConfirmationReference\" ~ '[^[:space:]]'\n    )\n) IS TRUE");
                    table.CheckConstraint("CK_financial_loss_cases_currency", "\"CurrencyCode\" ~ '^[A-Z]{3}$'");
                    table.CheckConstraint("CK_financial_loss_cases_identity", "\"SKU\" ~ '[^[:space:]]' AND\n\"IncidentKey\" ~ '[^[:space:]]'");
                    table.CheckConstraint("CK_financial_loss_cases_recoverable", "\"RecoverableAmount\" IS NULL OR\n(\n    \"ConfirmedLossAmount\" IS NOT NULL AND\n    \"RecoverableAmount\" <= \"ConfirmedLossAmount\"\n)");
                    table.CheckConstraint("CK_financial_loss_cases_status", "\"Status\" ~ '[^[:space:]]'");
                    table.CheckConstraint("CK_financial_loss_cases_timestamps", "\"LastObservedAtUtc\" >= \"FirstObservedAtUtc\"\nAND\n(\"ClosedAtUtc\" IS NULL OR\n \"ClosedAtUtc\" >= \"FirstObservedAtUtc\")\nAND\n(\"ConfirmedAtUtc\" IS NULL OR\n \"ConfirmedAtUtc\" >= \"FirstObservedAtUtc\")");
                    table.ForeignKey(
                        name: "FK_financial_loss_cases_organization_memberships_ConfirmedByUs~",
                        columns: x => new { x.ConfirmedByUserId, x.OrganizationId },
                        principalTable: "organization_memberships",
                        principalColumns: new[] { "UserId", "OrganizationId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_financial_loss_cases_organizations_OrganizationId",
                        column: x => x.OrganizationId,
                        principalTable: "organizations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_financial_loss_cases_stores_OrganizationId_StoreId",
                        columns: x => new { x.OrganizationId, x.StoreId },
                        principalTable: "stores",
                        principalColumns: new[] { "OrganizationId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_financial_loss_cases_users_ConfirmedByUserId",
                        column: x => x.ConfirmedByUserId,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_financial_loss_cases_warehouses_OrganizationId_WarehouseId",
                        columns: x => new { x.OrganizationId, x.WarehouseId },
                        principalTable: "warehouses",
                        principalColumns: new[] { "OrganizationId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "inventory_valuations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OrganizationId = table.Column<Guid>(type: "uuid", nullable: false),
                    StoreId = table.Column<Guid>(type: "uuid", nullable: false),
                    SKU = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    UnitCost = table.Column<decimal>(type: "numeric(18,6)", precision: 18, scale: 6, nullable: false),
                    CurrencyCode = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    Source = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    SourceReference = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    EffectiveFromUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    RecordedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_inventory_valuations", x => x.Id);
                    table.UniqueConstraint("AK_inventory_valuations_OrganizationId_StoreId_SKU_CurrencyCod~", x => new { x.OrganizationId, x.StoreId, x.SKU, x.CurrencyCode, x.Id });
                    table.CheckConstraint("CK_inventory_valuations_currency", "\"CurrencyCode\" ~ '^[A-Z]{3}$'");
                    table.CheckConstraint("CK_inventory_valuations_sku", "\"SKU\" ~ '[^[:space:]]'");
                    table.CheckConstraint("CK_inventory_valuations_source", "\"Source\" ~ '[^[:space:]]'");
                    table.CheckConstraint("CK_inventory_valuations_unit_cost", "\"UnitCost\" >= 0 AND\n\"UnitCost\" <> 'NaN'::numeric");
                    table.ForeignKey(
                        name: "FK_inventory_valuations_organizations_OrganizationId",
                        column: x => x.OrganizationId,
                        principalTable: "organizations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_inventory_valuations_stores_OrganizationId_StoreId",
                        columns: x => new { x.OrganizationId, x.StoreId },
                        principalTable: "stores",
                        principalColumns: new[] { "OrganizationId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "financial_recovery_transactions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OrganizationId = table.Column<Guid>(type: "uuid", nullable: false),
                    FinancialLossCaseId = table.Column<Guid>(type: "uuid", nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(28,6)", precision: 28, scale: 6, nullable: false),
                    CurrencyCode = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    RecoveryType = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    Source = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    TransactionReference = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    EvidenceReference = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    RecoveredAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    RecordedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    RecordedByUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    VerifiedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    VerifiedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_financial_recovery_transactions", x => x.Id);
                    table.CheckConstraint("CK_financial_recovery_transactions_amount", "\"Amount\" > 0 AND\n\"Amount\" <> 'NaN'::numeric");
                    table.CheckConstraint("CK_financial_recovery_transactions_currency", "\"CurrencyCode\" ~ '^[A-Z]{3}$'");
                    table.CheckConstraint("CK_financial_recovery_transactions_identity", "\"RecoveryType\" ~ '[^[:space:]]' AND\n\"Source\" ~ '[^[:space:]]' AND\n\"TransactionReference\" ~ '[^[:space:]]'");
                    table.CheckConstraint("CK_financial_recovery_transactions_timestamps", "\"RecordedAtUtc\" >= \"RecoveredAtUtc\"\nAND\n(\"VerifiedAtUtc\" IS NULL OR\n \"VerifiedAtUtc\" >= \"RecordedAtUtc\")");
                    table.CheckConstraint("CK_financial_recovery_transactions_verification", "(\n    (\n        \"VerifiedByUserId\" IS NULL AND\n        \"VerifiedAtUtc\" IS NULL\n    )\n    OR\n    (\n        \"VerifiedByUserId\" IS NOT NULL AND\n        \"VerifiedAtUtc\" IS NOT NULL AND\n        \"EvidenceReference\" IS NOT NULL AND\n        \"EvidenceReference\" ~ '[^[:space:]]'\n    )\n) IS TRUE");
                    table.ForeignKey(
                        name: "FK_financial_recovery_transactions_financial_loss_cases_Organi~",
                        columns: x => new { x.OrganizationId, x.CurrencyCode, x.FinancialLossCaseId },
                        principalTable: "financial_loss_cases",
                        principalColumns: new[] { "OrganizationId", "CurrencyCode", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_financial_recovery_transactions_organization_memberships_Re~",
                        columns: x => new { x.RecordedByUserId, x.OrganizationId },
                        principalTable: "organization_memberships",
                        principalColumns: new[] { "UserId", "OrganizationId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_financial_recovery_transactions_organization_memberships_Ve~",
                        columns: x => new { x.VerifiedByUserId, x.OrganizationId },
                        principalTable: "organization_memberships",
                        principalColumns: new[] { "UserId", "OrganizationId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_financial_recovery_transactions_organizations_OrganizationId",
                        column: x => x.OrganizationId,
                        principalTable: "organizations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_financial_recovery_transactions_users_RecordedByUserId",
                        column: x => x.RecordedByUserId,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_financial_recovery_transactions_users_VerifiedByUserId",
                        column: x => x.VerifiedByUserId,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "financial_exposures",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OrganizationId = table.Column<Guid>(type: "uuid", nullable: false),
                    StoreId = table.Column<Guid>(type: "uuid", nullable: false),
                    WarehouseId = table.Column<Guid>(type: "uuid", nullable: false),
                    AuditRunId = table.Column<Guid>(type: "uuid", nullable: false),
                    AuditResultId = table.Column<Guid>(type: "uuid", nullable: false),
                    InventoryValuationId = table.Column<Guid>(type: "uuid", nullable: true),
                    FinancialLossCaseId = table.Column<Guid>(type: "uuid", nullable: true),
                    SKU = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    DiscrepancyUnits = table.Column<long>(type: "bigint", nullable: false),
                    ExposureType = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    UnitCostSnapshot = table.Column<decimal>(type: "numeric(18,6)", precision: 18, scale: 6, nullable: true),
                    CurrencyCode = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: true),
                    EstimatedExposureAmount = table.Column<decimal>(type: "numeric(28,6)", precision: 28, scale: 6, nullable: true),
                    ObservedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_financial_exposures", x => x.Id);
                    table.CheckConstraint("CK_financial_exposures_case_currency", "\"FinancialLossCaseId\" IS NULL OR\n\"CurrencyCode\" IS NOT NULL");
                    table.CheckConstraint("CK_financial_exposures_identity", "\"SKU\" ~ '[^[:space:]]' AND\n\"ExposureType\" ~ '[^[:space:]]'");
                    table.CheckConstraint("CK_financial_exposures_units", "\"DiscrepancyUnits\" > 0 AND\n\"DiscrepancyUnits\" <= 2147483647");
                    table.CheckConstraint("CK_financial_exposures_valuation", "(\n    (\n        \"InventoryValuationId\" IS NULL AND\n        \"UnitCostSnapshot\" IS NULL AND\n        \"CurrencyCode\" IS NULL AND\n        \"EstimatedExposureAmount\" IS NULL\n    )\n    OR\n    (\n        \"InventoryValuationId\" IS NOT NULL AND\n        \"UnitCostSnapshot\" IS NOT NULL AND\n        \"UnitCostSnapshot\" >= 0 AND\n        \"UnitCostSnapshot\" <> 'NaN'::numeric AND\n        \"CurrencyCode\" IS NOT NULL AND\n        \"CurrencyCode\" ~ '^[A-Z]{3}$' AND\n        \"EstimatedExposureAmount\" IS NOT NULL AND\n        \"EstimatedExposureAmount\" =\n            \"DiscrepancyUnits\" * \"UnitCostSnapshot\"\n    )\n) IS TRUE");
                    table.ForeignKey(
                        name: "FK_financial_exposures_audit_results_AuditRunId_SKU_AuditResul~",
                        columns: x => new { x.AuditRunId, x.SKU, x.AuditResultId },
                        principalTable: "audit_results",
                        principalColumns: new[] { "AuditRunId", "SKU", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_financial_exposures_audit_runs_OrganizationId_StoreId_Wareh~",
                        columns: x => new { x.OrganizationId, x.StoreId, x.WarehouseId, x.AuditRunId },
                        principalTable: "audit_runs",
                        principalColumns: new[] { "OrganizationId", "StoreId", "WarehouseId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_financial_exposures_financial_loss_cases_OrganizationId_Sto~",
                        columns: x => new { x.OrganizationId, x.StoreId, x.WarehouseId, x.SKU, x.CurrencyCode, x.FinancialLossCaseId },
                        principalTable: "financial_loss_cases",
                        principalColumns: new[] { "OrganizationId", "StoreId", "WarehouseId", "SKU", "CurrencyCode", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_financial_exposures_inventory_valuations_OrganizationId_Sto~",
                        columns: x => new { x.OrganizationId, x.StoreId, x.SKU, x.CurrencyCode, x.InventoryValuationId },
                        principalTable: "inventory_valuations",
                        principalColumns: new[] { "OrganizationId", "StoreId", "SKU", "CurrencyCode", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_financial_exposures_organizations_OrganizationId",
                        column: x => x.OrganizationId,
                        principalTable: "organizations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_financial_exposures_stores_OrganizationId_StoreId",
                        columns: x => new { x.OrganizationId, x.StoreId },
                        principalTable: "stores",
                        principalColumns: new[] { "OrganizationId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_financial_exposures_warehouses_OrganizationId_WarehouseId",
                        columns: x => new { x.OrganizationId, x.WarehouseId },
                        principalTable: "warehouses",
                        principalColumns: new[] { "OrganizationId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_financial_exposures_AuditRunId_SKU_AuditResultId",
                table: "financial_exposures",
                columns: new[] { "AuditRunId", "SKU", "AuditResultId" });

            migrationBuilder.CreateIndex(
                name: "IX_financial_exposures_OrganizationId_FinancialLossCaseId",
                table: "financial_exposures",
                columns: new[] { "OrganizationId", "FinancialLossCaseId" });

            migrationBuilder.CreateIndex(
                name: "IX_financial_exposures_OrganizationId_ObservedAtUtc",
                table: "financial_exposures",
                columns: new[] { "OrganizationId", "ObservedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_financial_exposures_OrganizationId_StoreId_SKU_CurrencyCode~",
                table: "financial_exposures",
                columns: new[] { "OrganizationId", "StoreId", "SKU", "CurrencyCode", "InventoryValuationId" });

            migrationBuilder.CreateIndex(
                name: "IX_financial_exposures_OrganizationId_StoreId_WarehouseId_Audi~",
                table: "financial_exposures",
                columns: new[] { "OrganizationId", "StoreId", "WarehouseId", "AuditRunId" });

            migrationBuilder.CreateIndex(
                name: "IX_financial_exposures_OrganizationId_StoreId_WarehouseId_SKU_~",
                table: "financial_exposures",
                columns: new[] { "OrganizationId", "StoreId", "WarehouseId", "SKU", "CurrencyCode", "FinancialLossCaseId" });

            migrationBuilder.CreateIndex(
                name: "IX_financial_exposures_OrganizationId_WarehouseId",
                table: "financial_exposures",
                columns: new[] { "OrganizationId", "WarehouseId" });

            migrationBuilder.CreateIndex(
                name: "UX_financial_exposures_audit_result",
                table: "financial_exposures",
                column: "AuditResultId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_financial_loss_cases_ConfirmedByUserId_OrganizationId",
                table: "financial_loss_cases",
                columns: new[] { "ConfirmedByUserId", "OrganizationId" });

            migrationBuilder.CreateIndex(
                name: "IX_financial_loss_cases_OrganizationId_CurrencyCode_FirstObser~",
                table: "financial_loss_cases",
                columns: new[] { "OrganizationId", "CurrencyCode", "FirstObservedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_financial_loss_cases_OrganizationId_Status_LastObservedAtUtc",
                table: "financial_loss_cases",
                columns: new[] { "OrganizationId", "Status", "LastObservedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_financial_loss_cases_OrganizationId_WarehouseId",
                table: "financial_loss_cases",
                columns: new[] { "OrganizationId", "WarehouseId" });

            migrationBuilder.CreateIndex(
                name: "UX_financial_loss_cases_incident",
                table: "financial_loss_cases",
                columns: new[] { "OrganizationId", "IncidentKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_financial_recovery_transactions_OrganizationId_CurrencyCod~1",
                table: "financial_recovery_transactions",
                columns: new[] { "OrganizationId", "CurrencyCode", "RecoveredAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_financial_recovery_transactions_OrganizationId_CurrencyCode~",
                table: "financial_recovery_transactions",
                columns: new[] { "OrganizationId", "CurrencyCode", "FinancialLossCaseId" });

            migrationBuilder.CreateIndex(
                name: "IX_financial_recovery_transactions_OrganizationId_FinancialLos~",
                table: "financial_recovery_transactions",
                columns: new[] { "OrganizationId", "FinancialLossCaseId", "VerifiedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_financial_recovery_transactions_RecordedByUserId_Organizati~",
                table: "financial_recovery_transactions",
                columns: new[] { "RecordedByUserId", "OrganizationId" });

            migrationBuilder.CreateIndex(
                name: "IX_financial_recovery_transactions_VerifiedByUserId_Organizati~",
                table: "financial_recovery_transactions",
                columns: new[] { "VerifiedByUserId", "OrganizationId" });

            migrationBuilder.CreateIndex(
                name: "UX_financial_recovery_transactions_reference",
                table: "financial_recovery_transactions",
                columns: new[] { "OrganizationId", "Source", "TransactionReference" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_inventory_valuations_history",
                table: "inventory_valuations",
                columns: new[] { "OrganizationId", "StoreId", "SKU", "CurrencyCode", "EffectiveFromUtc" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "financial_exposures");

            migrationBuilder.DropTable(
                name: "financial_recovery_transactions");

            migrationBuilder.DropTable(
                name: "inventory_valuations");

            migrationBuilder.DropTable(
                name: "financial_loss_cases");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_audit_runs_OrganizationId_StoreId_WarehouseId_Id",
                table: "audit_runs");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_audit_results_AuditRunId_SKU_Id",
                table: "audit_results");

            migrationBuilder.CreateIndex(
                name: "IX_audit_runs_OrganizationId_StoreId",
                table: "audit_runs",
                columns: new[] { "OrganizationId", "StoreId" });
        }
    }
}
