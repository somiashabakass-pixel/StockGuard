using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using StockGuard.Infrastructure.Data.Entities;

namespace StockGuard.Infrastructure.Data.Configurations;

public sealed class UserSessionConfiguration
    : IEntityTypeConfiguration<UserSession>
{
    public void Configure(
        EntityTypeBuilder<UserSession> builder)
    {
        builder.ToTable("user_sessions", table =>
        {
            table.HasCheckConstraint(
                "CK_user_sessions_token_hash",
                "\"TokenHash\" ~ '^[0-9A-F]{64}$'");

            table.HasCheckConstraint(
                "CK_user_sessions_security_stamp",
                "length(\"SecurityStamp\") > 0");

            table.HasCheckConstraint(
                "CK_user_sessions_last_seen",
                "\"LastSeenAtUtc\" >= \"CreatedAtUtc\"");

            table.HasCheckConstraint(
                "CK_user_sessions_idle_expiration",
                "\"IdleExpiresAtUtc\" > \"CreatedAtUtc\" AND " +
                "\"IdleExpiresAtUtc\" >= \"LastSeenAtUtc\"");

            table.HasCheckConstraint(
                "CK_user_sessions_absolute_expiration",
                "\"AbsoluteExpiresAtUtc\" >= \"IdleExpiresAtUtc\"");

            table.HasCheckConstraint(
                "CK_user_sessions_revocation",
                "\"RevokedAtUtc\" IS NULL OR " +
                "\"RevokedAtUtc\" >= \"CreatedAtUtc\"");
        });

        builder.HasKey(x => x.Id);

        builder.Property(x => x.UserId)
            .IsRequired();

        builder.Property(x => x.TokenHash)
            .HasMaxLength(64)
            .IsRequired();

        builder.Property(x => x.SecurityStamp)
            .HasMaxLength(256)
            .IsRequired();

        builder.Property(x => x.CreatedAtUtc)
            .IsRequired();

        builder.Property(x => x.LastSeenAtUtc)
            .IsRequired();

        builder.Property(x => x.IdleExpiresAtUtc)
            .IsRequired();

        builder.Property(x => x.AbsoluteExpiresAtUtc)
            .IsRequired();

        builder.Property(x => x.RememberMe)
            .IsRequired();

        builder.HasOne(x => x.User)
            .WithMany()
            .HasForeignKey(x => x.UserId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(x => x.TokenHash)
            .IsUnique()
            .HasDatabaseName(
                "UX_user_sessions_token_hash");

        builder.HasIndex(x => new
            {
                x.UserId,
                x.RevokedAtUtc
            })
            .HasDatabaseName(
                "IX_user_sessions_user_revocation");

        builder.HasIndex(x => x.IdleExpiresAtUtc)
            .HasDatabaseName(
                "IX_user_sessions_idle_expiration");

        builder.HasIndex(x => x.AbsoluteExpiresAtUtc)
            .HasDatabaseName(
                "IX_user_sessions_absolute_expiration");

        builder.HasIndex(x => x.RevokedAtUtc)
            .HasDatabaseName(
                "IX_user_sessions_revoked_at");
    }
}