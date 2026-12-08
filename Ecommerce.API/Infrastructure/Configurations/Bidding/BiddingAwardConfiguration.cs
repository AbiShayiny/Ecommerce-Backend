using Ecommerce_Backend.Domain.Entities.Bidding;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Ecommerce_Backend.Infrastructure.Configurations.Bidding;

public sealed class BiddingAwardConfiguration : IEntityTypeConfiguration<BiddingAward>
{
    public void Configure(EntityTypeBuilder<BiddingAward> builder)
    {
        builder.ToTable("BiddingAwards", "dbo", table =>
        {
            table.HasCheckConstraint("CK_BiddingAwards_TotalAmount", "[TotalAmount] > 0");
            table.HasCheckConstraint("CK_BiddingAwards_Currency", "LEN([Currency]) = 3");
        });
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).UseIdentityColumn();
        builder.Property(x => x.Currency).HasMaxLength(3).IsUnicode(false).IsRequired();
        builder.Property(x => x.TotalAmount).HasPrecision(18, 2).IsRequired();
        builder.Property(x => x.AwardedAtUtc).HasPrecision(7).IsRequired();
        builder.Property(x => x.RowVersion).IsRowVersion().IsRequired();
        builder.HasAlternateKey(x => new { x.Id, x.BiddingRequestId });
        builder.HasIndex(x => x.BiddingRequestId).IsUnique()
            .HasDatabaseName("UX_BiddingAwards_BiddingRequestId");
        builder.HasOne<BiddingRequest>().WithMany().HasForeignKey(x => x.BiddingRequestId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasMany(x => x.Items).WithOne().HasForeignKey(x => new { x.BiddingAwardId, x.BiddingRequestId })
            .HasPrincipalKey(x => new { x.Id, x.BiddingRequestId }).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(x => x.Items).HasField("_items").UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}
