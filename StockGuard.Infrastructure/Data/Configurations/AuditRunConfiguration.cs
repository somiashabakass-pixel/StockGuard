using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using StockGuard.Infrastructure.Data.Entities;

namespace StockGuard.Infrastructure.Data.Configurations;

public class AuditRunConfiguration
    : IEntityTypeConfiguration<AuditRun>
{
    public void Configure(
        EntityTypeBuilder<AuditRun> builder)
    {
        builder.ToTable("audit_runs", table =>
        {
            table.HasCheckConstraint(
                "CK_audit_runs_nonnegative_counts",
                """
                "TotalProducts" >= 0 AND
                "MatchingProducts" >= 0 AND
                "MismatchedProducts" >= 0 AND
                "MissingProducts" >= 0 AND
                "TotalUnitsDiscrepancy" >= 0
                """);

            table.HasCheckConstraint(
                "CK_audit_runs_summary_consistency",
                """
                "TotalProducts"::bigint =
                    "MatchingProducts"::bigint +
                    "MismatchedProducts"::bigint +
                    "MissingProducts"::bigint
                """);

            table.HasCheckConstraint(
                "CK_audit_runs_timestamp_order",
                """
                "CompletedAtUtc" IS NULL OR
                "CompletedAtUtc" >= "StartedAtUtc"
                """);

            table.HasCheckConstraint(
                "CK_audit_runs_completed_timestamp",
                """
                "Status" <> 'Completed' OR
                "CompletedAtUtc" IS NOT NULL
                """);
        });

        builder.HasKey(x => x.Id);

        builder.HasIndex(x => new
        {
            x.OrganizationId,
            x.StoreId,
            x.WarehouseId,
            x.CompletedAtUtc,
            x.Id
        })
        .IsDescending(false, false, false, true, true)
        .HasFilter(
            "\"Status\" = 'Completed' AND \"CompletedAtUtc\" IS NOT NULL")
        .HasDatabaseName("IX_audit_runs_analytics_latest");


        builder.Property(x => x.Status)
            .IsRequired()
            .HasMaxLength(50);

        builder.Property(x => x.IdempotencyKey)
            .HasMaxLength(128);

        builder.Property(x => x.RequestHash)
            .HasMaxLength(64);

        builder.HasIndex(x => new
        {
            x.OrganizationId,
            x.IdempotencyKey
        })
        .IsUnique()
        .HasDatabaseName(
            "UX_audit_runs_organization_idempotency");

        builder.HasIndex(x => new
        {
            x.OrganizationId,
            x.StartedAtUtc
        });

        builder.HasOne(x => x.Organization)
            .WithMany()
            .HasForeignKey(x => x.OrganizationId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(x => x.Store)
            .WithMany()
            .HasForeignKey(x => new
            {
                x.OrganizationId,
                x.StoreId
            })
            .HasPrincipalKey(x => new
            {
                x.OrganizationId,
                x.Id
            })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(x => x.Warehouse)
            .WithMany()
            .HasForeignKey(x => new
            {
                x.OrganizationId,
                x.WarehouseId
            })
            .HasPrincipalKey(x => new
            {
                x.OrganizationId,
                x.Id
            })
            .OnDelete(DeleteBehavior.Restrict);
    }
}
