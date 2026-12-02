using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using StockGuard.Infrastructure.Data.Entities;

namespace StockGuard.Infrastructure.Data.Configurations;

public sealed class IntegrationConnectionConfiguration
    : IEntityTypeConfiguration<IntegrationConnection>
{
    public void Configure(
        EntityTypeBuilder<IntegrationConnection> builder)
    {
        builder.ToTable("integration_connections", table =>
        {
            table.HasCheckConstraint(
                "CK_integration_connections_provider",
                "\"Provider\" IN (1)");

            table.HasCheckConstraint(
                "CK_integration_connections_status",
                "\"Status\" IN (1, 2, 3, 4, 5)");

            table.HasCheckConstraint(
                "CK_integration_connections_domain",
                "length(btrim(\"ExternalStoreDomain\")) > 0");

            table.HasCheckConstraint(
                "CK_integration_connections_timestamps",
                "\"UpdatedAtUtc\" >= \"CreatedAtUtc\" AND " +
                "(\"ConnectedAtUtc\" IS NULL OR " +
                "\"ConnectedAtUtc\" >= \"CreatedAtUtc\") AND " +
                "(\"LastVerifiedAtUtc\" IS NULL OR " +
                "\"LastVerifiedAtUtc\" >= \"CreatedAtUtc\") AND " +
                "(\"DisconnectedAtUtc\" IS NULL OR " +
                "\"DisconnectedAtUtc\" >= \"CreatedAtUtc\")");

            table.HasCheckConstraint(
                "CK_integration_connections_connected_identity",
                "\"Status\" <> 2 OR " +
                "(\"ExternalStoreId\" IS NOT NULL AND " +
                "length(btrim(\"ExternalStoreId\")) > 0 AND " +
                "\"ConnectedAtUtc\" IS NOT NULL AND " +
                "\"LastVerifiedAtUtc\" IS NOT NULL AND " +
                "\"DisconnectedAtUtc\" IS NULL)");

            table.HasCheckConstraint(
                "CK_integration_connections_concurrency_token",
                "\"ConcurrencyToken\" <> " +
                "'00000000-0000-0000-0000-000000000000'::uuid");
        });

        builder.HasKey(x => x.Id);

        builder.HasAlternateKey(x => new
        {
            x.OrganizationId,
            x.Id
        });

        builder.HasAlternateKey(x => new
        {
            x.OrganizationId,
            x.StoreId,
            x.Id
        });

        builder.Property(x => x.Provider)
            .HasConversion<int>()
            .IsRequired();

        builder.Property(x => x.Status)
            .HasConversion<int>()
            .IsRequired();

        builder.Property(x => x.ExternalStoreDomain)
            .IsRequired()
            .HasMaxLength(255);

        builder.Property(x => x.ExternalStoreId)
            .HasMaxLength(255);

        builder.Property(x => x.ExternalStoreName)
            .HasMaxLength(255);

        builder.Property(x => x.LastFailureCode)
            .HasMaxLength(100);

        builder.Property(x => x.ConcurrencyToken)
            .IsRequired()
            .IsConcurrencyToken();

        builder.HasIndex(x => new
        {
            x.OrganizationId,
            x.StoreId,
            x.Provider
        }).IsUnique();

        builder.HasIndex(x => new
        {
            x.OrganizationId,
            x.Provider,
            x.ExternalStoreDomain
        }).IsUnique();

        builder.HasIndex(x => new
        {
            x.OrganizationId,
            x.Provider,
            x.ExternalStoreId
        }).IsUnique()
          .HasFilter("\"ExternalStoreId\" IS NOT NULL");

        builder.HasIndex(x => new
        {
            x.OrganizationId,
            x.Status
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
    }
}
