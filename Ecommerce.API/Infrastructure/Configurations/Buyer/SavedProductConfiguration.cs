using Ecommerce_Backend.Domain.Entities.Buyer;
using Ecommerce_Backend.Domain.Entities.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ProductEntity = Ecommerce_Backend.Domain.Entities.Product.Product;

namespace Ecommerce_Backend.Infrastructure.Configurations.Buyer;

public sealed class SavedProductConfiguration : IEntityTypeConfiguration<SavedProduct>
{
    public void Configure(EntityTypeBuilder<SavedProduct> builder)
    {
        builder.ToTable("SavedProducts", "dbo");
        builder.HasKey(saved => new { saved.BuyerUserId, saved.ProductId });
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(saved => saved.BuyerUserId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ProductEntity>().WithMany().HasForeignKey(saved => saved.ProductId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(saved => new { saved.BuyerUserId, saved.SavedAtUtc });
    }
}
