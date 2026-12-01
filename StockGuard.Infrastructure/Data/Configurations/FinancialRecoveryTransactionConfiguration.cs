using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using StockGuard.Infrastructure.Data.Entities;

namespace StockGuard.Infrastructure.Data.Configurations;

public sealed class FinancialRecoveryTransactionConfiguration
    : IEntityTypeConfiguration<FinancialRecoveryTransaction>
{
    public void Configure(
        EntityTypeBuilder<FinancialRecoveryTransaction> builder)
    {
        builder.ToTable("financial_recovery_transactions", table =>
        {
            table.HasCheckConstraint(
                "CK_financial_recovery_transactions_amount",
                """
                "Amount" > 0 AND
                "Amount" <> 'NaN'::numeric
                """);

            table.HasCheckConstraint(
                "CK_financial_recovery_transactions_currency",
                """
                "CurrencyCode" ~ '^[A-Z]{3}$'
                """);

            table.HasCheckConstraint(
                "CK_financial_recovery_transactions_identity",
                """
                "RecoveryType" ~ '[^[:space:]]' AND
                "Source" ~ '[^[:space:]]' AND
                "TransactionReference" ~ '[^[:space:]]'
                """);

            table.HasCheckConstraint(
                "CK_financial_recovery_transactions_timestamps",
                """
                "RecordedAtUtc" >= "RecoveredAtUtc"
                AND
                ("VerifiedAtUtc" IS NULL OR
                 "VerifiedAtUtc" >= "RecordedAtUtc")
                """);

            table.HasCheckConstraint(
                "CK_financial_recovery_transactions_verification",
                """
                (
                    (
                        "VerifiedByUserId" IS NULL AND
                        "VerifiedAtUtc" IS NULL
                    )
                    OR
                    (
                        "VerifiedByUserId" IS NOT NULL AND
                        "VerifiedAtUtc" IS NOT NULL AND
                        "EvidenceReference" IS NOT NULL AND
                        "EvidenceReference" ~ '[^[:space:]]'
                    )
                ) IS TRUE
                """);
        });

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Amount)
            .HasPrecision(28, 6)
            .IsRequired();

        builder.Property(x => x.CurrencyCode)
            .IsRequired()
            .HasMaxLength(3);

        builder.Property(x => x.RecoveryType)
            .IsRequired()
            .HasMaxLength(50);

        builder.Property(x => x.Source)
            .IsRequired()
            .HasMaxLength(100);

        builder.Property(x => x.TransactionReference)
            .IsRequired()
            .HasMaxLength(255);

        builder.Property(x => x.EvidenceReference)
            .HasMaxLength(500);

        builder.HasIndex(x => new
        {
            x.OrganizationId,
            x.Source,
            x.TransactionReference
        })
        .IsUnique()
        .HasDatabaseName(
            "UX_financial_recovery_transactions_reference");

        builder.HasIndex(x => new
        {
            x.OrganizationId,
            x.FinancialLossCaseId,
            x.VerifiedAtUtc
        });

        builder.HasIndex(x => new
        {
            x.OrganizationId,
            x.CurrencyCode,
            x.RecoveredAtUtc
        });

        builder.HasOne(x => x.Organization)
            .WithMany()
            .HasForeignKey(x => x.OrganizationId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(x => x.FinancialLossCase)
            .WithMany()
            .HasForeignKey(x => new
            {
                x.OrganizationId,
                x.CurrencyCode,
                x.FinancialLossCaseId
            })
            .HasPrincipalKey(x => new
            {
                x.OrganizationId,
                x.CurrencyCode,
                x.Id
            })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(x => x.RecordedByUser)
            .WithMany()
            .HasForeignKey(x => x.RecordedByUserId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(x => x.VerifiedByUser)
            .WithMany()
            .HasForeignKey(x => x.VerifiedByUserId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<OrganizationMembership>()
            .WithMany()
            .HasForeignKey(x => new
            {
                x.RecordedByUserId,
                x.OrganizationId
            })
            .HasPrincipalKey(x => new
            {
                x.UserId,
                x.OrganizationId
            })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<OrganizationMembership>()
            .WithMany()
            .HasForeignKey(x => new
            {
                x.VerifiedByUserId,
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
