using Ecommerce_Backend.Domain.Entities.Bidding;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ProductEntity = Ecommerce_Backend.Domain.Entities.Product.Product;

namespace Ecommerce_Backend.Infrastructure.Configurations.Bidding;

public sealed class SupplierBidItemConfiguration : IEntityTypeConfiguration<SupplierBidItem>
{
    public void Configure(EntityTypeBuilder<SupplierBidItem> builder)
    {
        builder.ToTable("SupplierBidItems", "dbo", table =>
        {
            table.HasCheckConstraint("CK_SupplierBidItems_Amounts",
                "[Quantity] > 0 AND [UnitPrice] > 0 AND [LineTotal] = [UnitPrice] * [Quantity]");
            table.HasCheckConstraint("CK_SupplierBidItems_Delivery", $"[DeliveryDays] BETWEEN 1 AND {SupplierBid.MaximumDeliveryDays}");
            table.HasCheckConstraint("CK_SupplierBidItems_Warranty", "[WarrantyMonths] BETWEEN 0 AND 120");
        });
        builder.Property(item => item.UnitPrice).HasPrecision(18, 2);
        builder.Property(item => item.LineTotal).HasPrecision(18, 2);
        builder.Property(item => item.Specifications).HasMaxLength(SupplierBid.TermsLimit);
        builder.Property(item => item.Terms).HasMaxLength(SupplierBid.TermsLimit);
        builder.HasOne<BiddingRequestItem>().WithMany().HasForeignKey(item => item.BiddingRequestItemId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ProductEntity>().WithMany().HasForeignKey(item => item.ProductId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(item => new { item.SupplierBidId, item.BiddingRequestItemId }).IsUnique();
    }
}
