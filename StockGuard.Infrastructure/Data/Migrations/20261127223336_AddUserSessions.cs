using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace StockGuard.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddUserSessions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "user_sessions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    TokenHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    SecurityStamp = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    LastSeenAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    IdleExpiresAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    AbsoluteExpiresAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    RevokedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    RememberMe = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_user_sessions", x => x.Id);
                    table.CheckConstraint("CK_user_sessions_absolute_expiration", "\"AbsoluteExpiresAtUtc\" >= \"IdleExpiresAtUtc\"");
                    table.CheckConstraint("CK_user_sessions_idle_expiration", "\"IdleExpiresAtUtc\" > \"CreatedAtUtc\" AND \"IdleExpiresAtUtc\" >= \"LastSeenAtUtc\"");
                    table.CheckConstraint("CK_user_sessions_last_seen", "\"LastSeenAtUtc\" >= \"CreatedAtUtc\"");
                    table.CheckConstraint("CK_user_sessions_revocation", "\"RevokedAtUtc\" IS NULL OR \"RevokedAtUtc\" >= \"CreatedAtUtc\"");
                    table.CheckConstraint("CK_user_sessions_security_stamp", "length(\"SecurityStamp\") > 0");
                    table.CheckConstraint("CK_user_sessions_token_hash", "\"TokenHash\" ~ '^[0-9A-F]{64}$'");
                    table.ForeignKey(
                        name: "FK_user_sessions_users_UserId",
                        column: x => x.UserId,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_user_sessions_absolute_expiration",
                table: "user_sessions",
                column: "AbsoluteExpiresAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_user_sessions_idle_expiration",
                table: "user_sessions",
                column: "IdleExpiresAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_user_sessions_revoked_at",
                table: "user_sessions",
                column: "RevokedAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_user_sessions_user_revocation",
                table: "user_sessions",
                columns: new[] { "UserId", "RevokedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "UX_user_sessions_token_hash",
                table: "user_sessions",
                column: "TokenHash",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "user_sessions");
        }
    }
}
