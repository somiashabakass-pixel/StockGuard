using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using StockGuard.Infrastructure.Data.Entities;

namespace StockGuard.Infrastructure.Data.Configurations;

public sealed class FinancialExposureConfiguration
    : IEntityTypeConfiguration<FinancialExposure>
{
    public void Configure(
        EntityTypeBuilder<FinancialExposure> builder)
    {
        builder.ToTable("financial_exposures", table =>
        {
            table.HasCheckConstraint(
                "CK_financial_exposures_units",
                """
                "DiscrepancyUnits" > 0 AND
                "DiscrepancyUnits" <= 2147483647
                """);

            table.HasCheckConstraint(
                "CK_financial_exposures_identity",
                """
                "SKU" ~ '[^[:space:]]' AND
                "ExposureType" ~ '[^[:space:]]'
                """);

            table.HasCheckConstraint(
                "CK_financial_exposures_valuation",
                """
                (
                    (
                        "InventoryValuationId" IS NULL AND
                        "UnitCostSnapshot" IS NULL AND
                        "CurrencyCode" IS NULL AND
                        "EstimatedExposureAmount" IS NULL
                    )
                    OR
                    (
                        "InventoryValuationId" IS NOT NULL AND
                        "UnitCostSnapshot" IS NOT NULL AND
                        "UnitCostSnapshot" >= 0 AND
                        "UnitCostSnapshot" <> 'NaN'::numeric AND
                        "CurrencyCode" IS NOT NULL AND
                        "CurrencyCode" ~ '^[A-Z]{3}$' AND
                        "EstimatedExposureAmount" IS NOT NULL AND
                        "EstimatedExposureAmount" =
                            "DiscrepancyUnits" * "UnitCostSnapshot"
                    )
                ) IS TRUE
                """);

            table.HasCheckConstraint(
                "CK_financial_exposures_case_currency",
                """
                "FinancialLossCaseId" IS NULL OR
                "CurrencyCode" IS NOT NULL
                """);
        });

        builder.HasKey(x => x.Id);

        builder.Property(x => x.SKU)
            .IsRequired()
            .HasMaxLength(255);

        builder.Property(x => x.ExposureType)
            .IsRequired()
            .HasMaxLength(50);

        builder.Property(x => x.CurrencyCode)
            .HasMaxLength(3);

        builder.Property(x => x.UnitCostSnapshot)
            .HasPrecision(18, 6);

        builder.Property(x => x.EstimatedExposureAmount)
            .HasPrecision(28, 6);

        builder.HasIndex(x => x.AuditResultId)
            .IsUnique()
            .HasDatabaseName(
                "UX_financial_exposures_audit_result");

        builder.HasIndex(x => new
        {
            x.OrganizationId,
            x.ObservedAtUtc
        });

        builder.HasIndex(x => new
        {
            x.OrganizationId,
            x.FinancialLossCaseId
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

        builder.HasOne(x => x.AuditRun)
            .WithMany()
            .HasForeignKey(x => new
            {
                x.OrganizationId,
                x.StoreId,
                x.WarehouseId,
                x.AuditRunId
            })
            .HasPrincipalKey(x => new
            {
                x.OrganizationId,
                x.StoreId,
                x.WarehouseId,
                x.Id
            })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(x => x.AuditResult)
            .WithMany()
            .HasForeignKey(x => new
            {
                x.AuditRunId,
                x.SKU,
                x.AuditResultId
            })
            .HasPrincipalKey(x => new
            {
                x.AuditRunId,
                x.SKU,
                x.Id
            })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(x => x.InventoryValuation)
            .WithMany()
            .HasForeignKey(x => new
            {
                x.OrganizationId,
                x.StoreId,
                x.SKU,
                x.CurrencyCode,
                x.InventoryValuationId
            })
            .HasPrincipalKey(x => new
            {
                x.OrganizationId,
                x.StoreId,
                x.SKU,
                x.CurrencyCode,
                x.Id
            })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(x => x.FinancialLossCase)
            .WithMany()
            .HasForeignKey(x => new
            {
                x.OrganizationId,
                x.StoreId,
                x.WarehouseId,
                x.SKU,
                x.CurrencyCode,
                x.FinancialLossCaseId
            })
            .HasPrincipalKey(x => new
            {
                x.OrganizationId,
                x.StoreId,
                x.WarehouseId,
                x.SKU,
                x.CurrencyCode,
                x.Id
            })
            .OnDelete(DeleteBehavior.Restrict);
    }
}
