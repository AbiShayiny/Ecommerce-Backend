using Ecommerce_Backend.Domain.Entities.Bidding;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Ecommerce_Backend.Infrastructure.Configurations.Bidding;

public sealed class BiddingAwardItemConfiguration : IEntityTypeConfiguration<BiddingAwardItem>
{
    public void Configure(EntityTypeBuilder<BiddingAwardItem> builder)
    {
        builder.ToTable("BiddingAwardItems", "dbo", table =>
        {
            table.HasCheckConstraint("CK_BiddingAwardItems_Quantity", "[Quantity] > 0");
            table.HasCheckConstraint("CK_BiddingAwardItems_UnitPrice", "[UnitPrice] > 0");
            table.HasCheckConstraint("CK_BiddingAwardItems_LineTotal", "[LineTotal] > 0 AND [LineTotal] = [UnitPrice] * [Quantity]");
        });
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).UseIdentityColumn();
        builder.Property(x => x.UnitPrice).HasPrecision(18, 2).IsRequired();
        builder.Property(x => x.LineTotal).HasPrecision(18, 2).IsRequired();
        builder.HasAlternateKey(x => new
            { x.Id, x.BiddingAwardId, x.SupplierId, x.BiddingOfferId, x.BiddingRequestItemId });
        builder.HasIndex(x => new { x.BiddingAwardId, x.BiddingRequestItemId }).IsUnique()
            .HasDatabaseName("UX_BiddingAwardItems_Award_RequestItem");
        builder.HasOne<BiddingRequestItem>().WithMany()
            .HasForeignKey(x => new { x.BiddingRequestId, x.BiddingRequestItemId })
            .HasPrincipalKey(x => new { x.BiddingRequestId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<BiddingOfferItem>().WithMany()
            .HasForeignKey(x => new { x.BiddingOfferId, x.BiddingRequestId, x.BiddingRequestItemId })
            .HasPrincipalKey(x => new { x.BiddingOfferId, x.BiddingRequestId, x.BiddingRequestItemId })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<BiddingOffer>().WithMany()
            .HasForeignKey(x => new { x.BiddingOfferId, x.BiddingRequestId, x.SupplierId })
            .HasPrincipalKey(x => new { x.Id, x.BiddingRequestId, x.SupplierId })
            .OnDelete(DeleteBehavior.Restrict);
    }
}
