using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace StockGuard.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddIntegrationConnectionFoundation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "integration_connections",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OrganizationId = table.Column<Guid>(type: "uuid", nullable: false),
                    StoreId = table.Column<Guid>(type: "uuid", nullable: false),
                    Provider = table.Column<int>(type: "integer", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    ExternalStoreDomain = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    ExternalStoreId = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                    ExternalStoreName = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ConnectedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    LastVerifiedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    DisconnectedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    LastFailureCode = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    ConcurrencyToken = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_integration_connections", x => x.Id);
                    table.UniqueConstraint("AK_integration_connections_OrganizationId_Id", x => new { x.OrganizationId, x.Id });
                    table.UniqueConstraint("AK_integration_connections_OrganizationId_StoreId_Id", x => new { x.OrganizationId, x.StoreId, x.Id });
                    table.CheckConstraint("CK_integration_connections_concurrency_token", "\"ConcurrencyToken\" <> '00000000-0000-0000-0000-000000000000'::uuid");
                    table.CheckConstraint("CK_integration_connections_connected_identity", "\"Status\" <> 2 OR (\"ExternalStoreId\" IS NOT NULL AND length(btrim(\"ExternalStoreId\")) > 0 AND \"ConnectedAtUtc\" IS NOT NULL AND \"LastVerifiedAtUtc\" IS NOT NULL AND \"DisconnectedAtUtc\" IS NULL)");
                    table.CheckConstraint("CK_integration_connections_domain", "length(btrim(\"ExternalStoreDomain\")) > 0");
                    table.CheckConstraint("CK_integration_connections_provider", "\"Provider\" IN (1)");
                    table.CheckConstraint("CK_integration_connections_status", "\"Status\" IN (1, 2, 3, 4, 5)");
                    table.CheckConstraint("CK_integration_connections_timestamps", "\"UpdatedAtUtc\" >= \"CreatedAtUtc\" AND (\"ConnectedAtUtc\" IS NULL OR \"ConnectedAtUtc\" >= \"CreatedAtUtc\") AND (\"LastVerifiedAtUtc\" IS NULL OR \"LastVerifiedAtUtc\" >= \"CreatedAtUtc\") AND (\"DisconnectedAtUtc\" IS NULL OR \"DisconnectedAtUtc\" >= \"CreatedAtUtc\")");
                    table.ForeignKey(
                        name: "FK_integration_connections_organizations_OrganizationId",
                        column: x => x.OrganizationId,
                        principalTable: "organizations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_integration_connections_stores_OrganizationId_StoreId",
                        columns: x => new { x.OrganizationId, x.StoreId },
                        principalTable: "stores",
                        principalColumns: new[] { "OrganizationId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_integration_connections_OrganizationId_Provider_ExternalSt~1",
                table: "integration_connections",
                columns: new[] { "OrganizationId", "Provider", "ExternalStoreId" },
                unique: true,
                filter: "\"ExternalStoreId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_integration_connections_OrganizationId_Provider_ExternalSto~",
                table: "integration_connections",
                columns: new[] { "OrganizationId", "Provider", "ExternalStoreDomain" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_integration_connections_OrganizationId_Status",
                table: "integration_connections",
                columns: new[] { "OrganizationId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_integration_connections_OrganizationId_StoreId_Provider",
                table: "integration_connections",
                columns: new[] { "OrganizationId", "StoreId", "Provider" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "integration_connections");
        }
    }
}
