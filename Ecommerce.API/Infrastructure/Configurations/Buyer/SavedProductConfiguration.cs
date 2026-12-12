using BuyerEntity = Ecommerce_Backend.Domain.Entities.Buyer.Buyer;
using SavedProduct = Ecommerce_Backend.Domain.Entities.Buyer.SavedProduct;
using ProductEntity = Ecommerce_Backend.Domain.Entities.Product.Product;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Ecommerce_Backend.Infrastructure.Configurations.Buyer;

public sealed class SavedProductConfiguration : IEntityTypeConfiguration<SavedProduct>
{
    public void Configure(EntityTypeBuilder<SavedProduct> builder)
    {
        builder.HasKey(item => new { item.BuyerId, item.ProductId });
        builder.Property(item => item.SavedAtUtc).IsRequired();
        builder.HasOne<BuyerEntity>().WithMany().HasForeignKey(item => item.BuyerId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<ProductEntity>().WithMany().HasForeignKey(item => item.ProductId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(item => new { item.BuyerId, item.SavedAtUtc });
    }
}
