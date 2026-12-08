using Ecommerce_Backend.Domain.Entities.Bidding;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using CategoryEntity = Ecommerce_Backend.Domain.Entities.Category.Category;
using ProductEntity = Ecommerce_Backend.Domain.Entities.Product.Product;

namespace Ecommerce_Backend.Infrastructure.Configurations.Bidding;

public sealed class BiddingRequestItemConfiguration : IEntityTypeConfiguration<BiddingRequestItem>
{
    public void Configure(EntityTypeBuilder<BiddingRequestItem> builder)
    {
        builder.ToTable("BiddingRequestItems", "dbo", table =>
        {
            table.HasCheckConstraint("CK_BiddingRequestItems_Quantity", "[Quantity] > 0");
            table.HasCheckConstraint("CK_BiddingRequestItems_Budget", "[TargetBudget] IS NULL OR [TargetBudget] > 0");
            table.HasCheckConstraint("CK_BiddingRequestItems_Order", $"[DisplayOrder] BETWEEN 0 AND {BiddingRequest.ItemLimit - 1}");
        });

        builder.Property(item => item.ProductName).HasMaxLength(BiddingRequestItem.ProductNameLimit).IsRequired();
        builder.Property(item => item.Specifications).HasMaxLength(BiddingRequestItem.SpecificationsLimit).IsRequired();
        builder.Property(item => item.TargetBudget).HasPrecision(18, 2);
        builder.HasAlternateKey(item => new { item.BiddingRequestId, item.Id });
        builder.HasOne<CategoryEntity>().WithMany().HasForeignKey(item => item.CategoryId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ProductEntity>().WithMany().HasForeignKey(item => item.ReferenceProductId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(item => new { item.BiddingRequestId, item.DisplayOrder });
    }
}
