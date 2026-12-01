using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using StockGuard.Infrastructure.Data.Entities;

namespace StockGuard.Infrastructure.Data.Configurations;

public sealed class FinancialLossCaseConfiguration
    : IEntityTypeConfiguration<FinancialLossCase>
{
    public void Configure(
        EntityTypeBuilder<FinancialLossCase> builder)
    {
        builder.ToTable("financial_loss_cases", table =>
        {
            table.HasCheckConstraint(
                "CK_financial_loss_cases_amounts",
                """
                ("PotentialLossAmount" IS NULL OR
                 ("PotentialLossAmount" >= 0 AND
                  "PotentialLossAmount" <> 'NaN'::numeric))
                AND
                ("ConfirmedLossAmount" IS NULL OR
                 ("ConfirmedLossAmount" >= 0 AND
                  "ConfirmedLossAmount" <> 'NaN'::numeric))
                AND
                ("RecoverableAmount" IS NULL OR
                 ("RecoverableAmount" >= 0 AND
                  "RecoverableAmount" <> 'NaN'::numeric))
                """);

            table.HasCheckConstraint(
                "CK_financial_loss_cases_recoverable",
                """
                "RecoverableAmount" IS NULL OR
                (
                    "ConfirmedLossAmount" IS NOT NULL AND
                    "RecoverableAmount" <= "ConfirmedLossAmount"
                )
                """);

            table.HasCheckConstraint(
                "CK_financial_loss_cases_currency",
                """
                "CurrencyCode" ~ '^[A-Z]{3}$'
                """);

            table.HasCheckConstraint(
                "CK_financial_loss_cases_identity",
                """
                "SKU" ~ '[^[:space:]]' AND
                "IncidentKey" ~ '[^[:space:]]'
                """);

            table.HasCheckConstraint(
                "CK_financial_loss_cases_status",
                """
                "Status" ~ '[^[:space:]]'
                """);

            table.HasCheckConstraint(
                "CK_financial_loss_cases_timestamps",
                """
                "LastObservedAtUtc" >= "FirstObservedAtUtc"
                AND
                ("ClosedAtUtc" IS NULL OR
                 "ClosedAtUtc" >= "FirstObservedAtUtc")
                AND
                ("ConfirmedAtUtc" IS NULL OR
                 "ConfirmedAtUtc" >= "FirstObservedAtUtc")
                """);

            table.HasCheckConstraint(
                "CK_financial_loss_cases_confirmation",
                """
                (
                    (
                        "ConfirmedLossAmount" IS NULL AND
                        "ConfirmedAtUtc" IS NULL AND
                        "ConfirmedByUserId" IS NULL
                    )
                    OR
                    (
                        "ConfirmedLossAmount" IS NOT NULL AND
                        "ConfirmedAtUtc" IS NOT NULL AND
                        "ConfirmedByUserId" IS NOT NULL AND
                        "ConfirmationReference" IS NOT NULL AND
                        "ConfirmationReference" ~ '[^[:space:]]'
                    )
                ) IS TRUE
                """);
        });

        builder.HasKey(x => x.Id);

        builder.Property(x => x.SKU)
            .IsRequired()
            .HasMaxLength(255);

        builder.Property(x => x.IncidentKey)
            .IsRequired()
            .HasMaxLength(128);

        builder.Property(x => x.CurrencyCode)
            .IsRequired()
            .HasMaxLength(3);

        builder.Property(x => x.Status)
            .IsRequired()
            .HasMaxLength(50);

        builder.Property(x => x.PotentialLossAmount)
            .HasPrecision(28, 6);

        builder.Property(x => x.ConfirmedLossAmount)
            .HasPrecision(28, 6);

        builder.Property(x => x.RecoverableAmount)
            .HasPrecision(28, 6);

        builder.Property(x => x.ConfirmationReference)
            .HasMaxLength(500);

        builder.HasAlternateKey(x => new
        {
            x.OrganizationId,
            x.StoreId,
            x.WarehouseId,
            x.SKU,
            x.CurrencyCode,
            x.Id
        });

        builder.HasAlternateKey(x => new
        {
            x.OrganizationId,
            x.CurrencyCode,
            x.Id
        });

        builder.HasIndex(x => new
        {
            x.OrganizationId,
            x.IncidentKey
        })
        .IsUnique()
        .HasDatabaseName(
            "UX_financial_loss_cases_incident");

        builder.HasIndex(x => new
        {
            x.OrganizationId,
            x.Status,
            x.LastObservedAtUtc
        });

        builder.HasIndex(x => new
        {
            x.OrganizationId,
            x.CurrencyCode,
            x.FirstObservedAtUtc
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

        builder.HasOne(x => x.ConfirmedByUser)
            .WithMany()
            .HasForeignKey(x => x.ConfirmedByUserId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<OrganizationMembership>()
            .WithMany()
            .HasForeignKey(x => new
            {
                x.ConfirmedByUserId,
                x.OrganizationId
            })
            .HasPrincipalKey(x => new
            {
                x.UserId,
                x.OrganizationId
            })
            .OnDelete(DeleteBehavior.Restrict);
    }
}
