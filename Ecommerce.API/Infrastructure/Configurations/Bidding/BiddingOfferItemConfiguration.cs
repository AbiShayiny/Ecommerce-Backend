using Ecommerce_Backend.Domain.Entities.Bidding;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Ecommerce_Backend.Infrastructure.Configurations.Bidding;

public sealed class BiddingOfferItemConfiguration : IEntityTypeConfiguration<BiddingOfferItem>
{
    public void Configure(EntityTypeBuilder<BiddingOfferItem> builder)
    {
        builder.ToTable("BiddingOfferItems", "dbo", table =>
        {
            table.HasCheckConstraint("CK_BiddingOfferItems_Quantity", "[Quantity] > 0");
            table.HasCheckConstraint("CK_BiddingOfferItems_UnitPrice", "[UnitPrice] > 0");
            table.HasCheckConstraint("CK_BiddingOfferItems_LineTotal", "[LineTotal] > 0 AND [LineTotal] = [UnitPrice] * [Quantity]");
        });
        builder.HasKey(item => item.Id);
        builder.Property(item => item.Id).UseIdentityColumn();
        builder.Property(item => item.UnitPrice).HasPrecision(18, 2).IsRequired();
        builder.Property(item => item.LineTotal).HasPrecision(18, 2).IsRequired();
        builder.HasIndex(item => new { item.BiddingOfferId, item.BiddingRequestItemId })
            .IsUnique().HasDatabaseName("UX_BiddingOfferItems_Offer_RequestItem");
        builder.HasAlternateKey(item => new { item.BiddingOfferId, item.BiddingRequestId, item.BiddingRequestItemId });
        builder.HasOne<BiddingRequestItem>().WithMany()
            .HasForeignKey(item => new { item.BiddingRequestId, item.BiddingRequestItemId })
            .HasPrincipalKey(requestItem => new { requestItem.BiddingRequestId, requestItem.Id })
            .OnDelete(DeleteBehavior.Restrict);
    }
}
