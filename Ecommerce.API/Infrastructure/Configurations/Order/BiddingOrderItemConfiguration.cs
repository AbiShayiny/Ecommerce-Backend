using Ecommerce_Backend.Domain.Entities.Order;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Ecommerce_Backend.Infrastructure.Configurations.Order;

public sealed class BiddingOrderItemConfiguration : IEntityTypeConfiguration<BiddingOrderItem>
{
    public void Configure(EntityTypeBuilder<BiddingOrderItem> builder)
    {
        builder.ToTable("BiddingOrderItems", "dbo", table =>
        {
            table.HasCheckConstraint("CK_BiddingOrderItems_Award", "[BiddingAwardId] > 0");
            table.HasCheckConstraint("CK_BiddingOrderItems_Quantity", "[Quantity] > 0");
            table.HasCheckConstraint("CK_BiddingOrderItems_UnitPrice", "[UnitPrice] > 0");
            table.HasCheckConstraint("CK_BiddingOrderItems_LineTotal", "[LineTotal] > 0 AND [LineTotal] = [UnitPrice] * [Quantity]");
        });
        builder.HasKey(item => new { item.OrderId, item.BiddingAwardItemId });
        builder.Property(item => item.UnitPrice).HasPrecision(18, 2).IsRequired();
        builder.Property(item => item.LineTotal).HasPrecision(18, 2).IsRequired();
        builder.HasIndex(item => item.BiddingAwardItemId).IsUnique()
            .HasDatabaseName("UX_BiddingOrderItems_BiddingAwardItemId");
        builder.HasOne<Ecommerce_Backend.Domain.Entities.Bidding.BiddingAwardItem>().WithMany()
            .HasForeignKey(item => new
                { item.BiddingAwardItemId, item.BiddingAwardId, item.SupplierId, item.BiddingOfferId, item.BiddingRequestItemId })
            .HasPrincipalKey(item => new
                { item.Id, item.BiddingAwardId, item.SupplierId, item.BiddingOfferId, item.BiddingRequestItemId })
            .OnDelete(DeleteBehavior.Restrict);
    }
}
