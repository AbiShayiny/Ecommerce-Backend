using Ecommerce_Backend.Domain.Entities.Product;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ProductEntity = Ecommerce_Backend.Domain.Entities.Product.Product;

namespace Ecommerce_Backend.Infrastructure.Configurations.Product
{
    public sealed class ProductSpecificationConfiguration : IEntityTypeConfiguration<ProductSpecification>
    {
        public void Configure(EntityTypeBuilder<ProductSpecification> builder)
        {
            builder.HasKey(specification => specification.Id);
            builder.Property(specification => specification.Id).ValueGeneratedOnAdd();

            builder.Property(specification => specification.Key).IsRequired().HasMaxLength(100);
            builder.Property(specification => specification.Value).IsRequired().HasMaxLength(500);

            builder.HasOne<ProductEntity>()
                .WithMany(product => product.Specifications)
                .HasForeignKey(specification => specification.ProductId)
                .IsRequired()
                .OnDelete(DeleteBehavior.Restrict);
        }
    }
}
