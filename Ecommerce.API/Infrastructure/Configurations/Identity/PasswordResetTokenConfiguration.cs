using Ecommerce_Backend.Domain.Entities.Identity;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Ecommerce_Backend.Infrastructure.Configurations.Identity;

public sealed class PasswordResetTokenConfiguration : IEntityTypeConfiguration<PasswordResetToken>
{
    public void Configure(EntityTypeBuilder<PasswordResetToken> builder)
    {
        builder.ToTable("PasswordResetTokens", "dbo");
        builder.HasKey(token => token.TokenHash);
        builder.Property(token => token.TokenHash)
            .HasColumnType("binary(32)")
            .IsRequired()
            .ValueGeneratedNever();
        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(token => token.UserId)
            .IsRequired()
            .OnDelete(DeleteBehavior.Cascade);
        builder.Property(token => token.CreatedAtUtc)
            .HasColumnType("datetime2")
            .IsRequired();
        builder.Property(token => token.ExpiresAtUtc)
            .HasColumnType("datetime2")
            .IsRequired();
        builder.Property(token => token.ConsumedAtUtc)
            .HasColumnType("datetime2")
            .IsRequired(false);
        builder.HasIndex(token => token.UserId);
        builder.HasIndex(token => token.ExpiresAtUtc);
        builder.HasIndex(token => token.UserId, "UX_PasswordResetTokens_UnconsumedUser")
            .IsUnique()
            .HasFilter("[ConsumedAtUtc] IS NULL");
    }
}
