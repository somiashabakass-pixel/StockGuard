using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using StockGuard.Infrastructure.Data.Entities;

namespace StockGuard.Infrastructure.Data.Configurations;

public class AuditResultConfiguration
    : IEntityTypeConfiguration<AuditResultEntity>
{
    public void Configure(
        EntityTypeBuilder<AuditResultEntity> builder)
    {
        builder.ToTable("audit_results", table =>
        {
            table.HasCheckConstraint(
                "CK_audit_results_nonnegative_quantities",
                """
                ("ShopifyQuantity" IS NULL OR
                 "ShopifyQuantity" >= 0) AND
                ("WarehouseQuantity" IS NULL OR
                 "WarehouseQuantity" >= 0)
                """);

            table.HasCheckConstraint(
                "CK_audit_results_valid_sku",
                """
                "SKU" ~ '[^[:space:]]'
                """);

            table.HasCheckConstraint(
                "CK_audit_results_consistency",
                """
                (
                    (
                        "Status" = 'Match' AND
                        "ShopifyQuantity" IS NOT NULL AND
                        "WarehouseQuantity" IS NOT NULL AND
                        "ShopifyQuantity" = "WarehouseQuantity" AND
                        "Difference" IS NOT NULL AND
                        "Difference" = 0 AND
                        "Severity" = 'None'
                    )
                    OR
                    (
                        "Status" = 'Mismatch' AND
                        "ShopifyQuantity" IS NOT NULL AND
                        "WarehouseQuantity" IS NOT NULL AND
                        "Difference" IS NOT NULL AND
                        "Difference" <> 0 AND
                        "Difference"::bigint =
                            "ShopifyQuantity"::bigint -
                            "WarehouseQuantity"::bigint AND
                        "Severity" IN ('Low', 'Medium', 'High')
                    )
                    OR
                    (
                        "Status" = 'Missing from Shopify' AND
                        "ShopifyQuantity" IS NULL AND
                        "WarehouseQuantity" IS NOT NULL AND
                        "Difference" IS NULL AND
                        "Severity" = 'Missing'
                    )
                    OR
                    (
                        "Status" = 'Missing from Warehouse' AND
                        "ShopifyQuantity" IS NOT NULL AND
                        "WarehouseQuantity" IS NULL AND
                        "Difference" IS NULL AND
                        "Severity" = 'Missing'
                    )
                ) IS TRUE
                """);
        });

        builder.HasKey(x => x.Id);

        builder.Property(x => x.SKU)
            .IsRequired()
            .HasMaxLength(255);

        builder.Property(x => x.Status)
            .IsRequired()
            .HasMaxLength(50);

        builder.Property(x => x.Severity)
            .IsRequired()
            .HasMaxLength(20);

        builder.HasIndex(x => new
        {
            x.AuditRunId,
            x.SKU
        }).IsUnique();

        builder.HasIndex(x => new
        {
            x.AuditRunId,
            x.Severity
        });

        builder.HasOne(x => x.AuditRun)
            .WithMany()
            .HasForeignKey(x => x.AuditRunId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
