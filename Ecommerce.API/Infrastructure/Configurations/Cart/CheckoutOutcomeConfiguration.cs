using Ecommerce_Backend.Domain.Entities.Cart;
using Ecommerce_Backend.Domain.Entities.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Ecommerce_Backend.Infrastructure.Configurations.Cart;

public sealed class CheckoutOutcomeConfiguration : IEntityTypeConfiguration<CheckoutOutcome>
{
    public void Configure(EntityTypeBuilder<CheckoutOutcome> builder)
    {
        builder.ToTable("CheckoutOutcomes", "dbo");
        builder.HasKey(outcome => new { outcome.BuyerUserId, outcome.CheckoutKey });
        builder.Property(outcome => outcome.RequestFingerprint).HasMaxLength(32).IsUnicode(false).IsRequired();
        builder.Property(outcome => outcome.ResponseJson).IsRequired();
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(outcome => outcome.BuyerUserId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
