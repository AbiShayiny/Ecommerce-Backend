using System;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Ecommerce_Backend.Infrastructure.Configurations.Identity;

public sealed class AuthRefreshTokenConfiguration : IEntityTypeConfiguration<AuthRefreshToken>
{
    public void Configure(EntityTypeBuilder<AuthRefreshToken> builder)
    {
        builder.ToTable("AuthRefreshTokens", "dbo");

        builder.HasKey(token => token.TokenHash);

        builder.Property(token => token.TokenHash)
            .HasColumnType("binary(32)")
            .IsRequired()
            .ValueGeneratedNever();

        builder.HasOne<AuthSession>()
            .WithMany()
            .HasForeignKey(token => token.SessionId)
            .IsRequired()
            .OnDelete(DeleteBehavior.Cascade);

        builder.Property(token => token.IssuedAtUtc)
            .HasColumnType("datetime2")
            .IsRequired()
            .HasConversion(
                value => value,
                value => DateTime.SpecifyKind(value, DateTimeKind.Utc));

        builder.Property(token => token.ConsumedAtUtc)
            .HasColumnType("datetime2")
            .IsRequired(false)
            .HasConversion(
                value => value,
                value => value.HasValue
                    ? DateTime.SpecifyKind(value.Value, DateTimeKind.Utc)
                    : (DateTime?)null);

        builder.HasIndex(token => token.SessionId)
            .HasDatabaseName("IX_AuthRefreshTokens_SessionId")
            .IsUnique(false);

        builder.HasIndex(token => token.SessionId, "UX_AuthRefreshTokens_UnconsumedSession")
            .HasDatabaseName("UX_AuthRefreshTokens_UnconsumedSession")
            .IsUnique()
            .HasFilter("[ConsumedAtUtc] IS NULL");
    }
}
