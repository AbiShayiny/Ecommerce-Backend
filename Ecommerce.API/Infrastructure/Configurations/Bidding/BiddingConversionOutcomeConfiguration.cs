using Ecommerce_Backend.Domain.Entities.Bidding;
using Ecommerce_Backend.Domain.Entities.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Ecommerce_Backend.Infrastructure.Configurations.Bidding;

public sealed class BiddingConversionOutcomeConfiguration : IEntityTypeConfiguration<BiddingConversionOutcome>
{
    public void Configure(EntityTypeBuilder<BiddingConversionOutcome> builder)
    {
        builder.ToTable("BiddingConversionOutcomes", "dbo");
        builder.HasKey(x => new { x.BuyerUserId, x.IdempotencyKey });
        builder.Property(x => x.RequestFingerprint).HasMaxLength(128).IsUnicode(false).IsRequired();
        builder.Property(x => x.ResponseJson).IsRequired();
        builder.HasIndex(x => new { x.BuyerUserId, x.RequestId });
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.BuyerUserId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
