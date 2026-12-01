using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using StockGuard.Infrastructure.Data.Entities;

namespace StockGuard.Infrastructure.Data.Configurations;

public sealed class InventoryValuationConfiguration
    : IEntityTypeConfiguration<InventoryValuation>
{
    public void Configure(
        EntityTypeBuilder<InventoryValuation> builder)
    {
        builder.ToTable("inventory_valuations", table =>
        {
            table.HasCheckConstraint(
                "CK_inventory_valuations_unit_cost",
                """
                "UnitCost" >= 0 AND
                "UnitCost" <> 'NaN'::numeric
                """);

            table.HasCheckConstraint(
                "CK_inventory_valuations_currency",
                """
                "CurrencyCode" ~ '^[A-Z]{3}$'
                """);

            table.HasCheckConstraint(
                "CK_inventory_valuations_sku",
                """
                "SKU" ~ '[^[:space:]]'
                """);

            table.HasCheckConstraint(
                "CK_inventory_valuations_source",
                """
                "Source" ~ '[^[:space:]]'
                """);
        });

        builder.HasKey(x => x.Id);

        builder.Property(x => x.SKU)
            .IsRequired()
            .HasMaxLength(255);

        builder.Property(x => x.UnitCost)
            .HasPrecision(18, 6)
            .IsRequired();

        builder.Property(x => x.CurrencyCode)
            .IsRequired()
            .HasMaxLength(3);

        builder.Property(x => x.Source)
            .IsRequired()
            .HasMaxLength(100);

        builder.Property(x => x.SourceReference)
            .HasMaxLength(500);

        builder.Property(x => x.EffectiveFromUtc)
            .IsRequired();

        builder.Property(x => x.RecordedAtUtc)
            .IsRequired();

        builder.HasAlternateKey(x => new
        {
            x.OrganizationId,
            x.StoreId,
            x.SKU,
            x.CurrencyCode,
            x.Id
        });

        builder.HasIndex(x => new
        {
            x.OrganizationId,
            x.StoreId,
            x.SKU,
            x.CurrencyCode,
            x.EffectiveFromUtc
        })
        .IsUnique()
        .HasDatabaseName(
            "UX_inventory_valuations_history");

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
    }
}
