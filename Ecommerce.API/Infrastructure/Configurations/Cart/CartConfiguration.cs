using Ecommerce_Backend.Domain.Entities.Cart;
using Ecommerce_Backend.Domain.Entities.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using CartEntity = Ecommerce_Backend.Domain.Entities.Cart.Cart;
using ProductEntity = Ecommerce_Backend.Domain.Entities.Product.Product;

namespace Ecommerce_Backend.Infrastructure.Configurations.Cart;

public sealed class CartConfiguration : IEntityTypeConfiguration<CartEntity>, IEntityTypeConfiguration<CartItem>
{
    public void Configure(EntityTypeBuilder<CartEntity> builder)
    {
        builder.ToTable("Carts", "dbo");
        builder.HasKey(cart => cart.BuyerUserId);
        builder.Property(cart => cart.BuyerUserId).ValueGeneratedNever();
        builder.HasOne<ApplicationUser>().WithOne().HasForeignKey<CartEntity>(cart => cart.BuyerUserId)
            .OnDelete(DeleteBehavior.Restrict);
    }

    public void Configure(EntityTypeBuilder<CartItem> builder)
    {
        builder.ToTable("CartItems", "dbo", table => table.HasCheckConstraint(
            "CK_CartItems_PositiveQuantity", "[Quantity] > 0"));
        builder.HasKey(item => new { item.BuyerUserId, item.ProductId });
        builder.HasOne<CartEntity>().WithMany().HasForeignKey(item => item.BuyerUserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ProductEntity>().WithMany().HasForeignKey(item => item.ProductId).OnDelete(DeleteBehavior.Restrict);
    }
}
