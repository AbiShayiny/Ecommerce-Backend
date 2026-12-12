using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ProductEntity = Ecommerce_Backend.Domain.Entities.Product.Product;

namespace Ecommerce_Backend.Infrastructure.Configurations.Product
{
    public sealed class ProductConfiguration : IEntityTypeConfiguration<ProductEntity>
    {
        public void Configure(EntityTypeBuilder<ProductEntity> builder)
        {
            builder.HasKey(product => product.Id);
            builder.Property(product => product.Id).ValueGeneratedOnAdd();

            builder.Property(product => product.SupplierId).IsRequired();
            builder.Property(product => product.CategoryId).IsRequired();

            builder.Property(product => product.Name).IsRequired().HasMaxLength(200);
            builder.Property(product => product.Brand).IsRequired(false).HasMaxLength(100);
            builder.Property(product => product.Description).IsRequired().HasMaxLength(2000);
            builder.Property(product => product.Price).IsRequired().HasPrecision(18, 2);
            builder.Property(product => product.StockQuantity).IsRequired().IsConcurrencyToken();
            builder.Property(product => product.WarrantyDurationMonths).IsRequired();

            builder.Property(product => product.Status).IsRequired();
            builder.Property(product => product.ModerationStatus).IsRequired();
            builder.Property(product => product.SuspensionReason).IsRequired(false);
            builder.Property(product => product.SuspendedAt).IsRequired(false);

            builder.Property(product => product.CreatedAt).IsRequired();
            builder.Property(product => product.UpdatedAt).IsRequired(false);
        }
    }
}
