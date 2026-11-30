using Ecommerce_Backend.Domain.Entities.Product;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Ecommerce_Backend.Infrastructure.Configurations.Product
{
    public sealed class ProductImageConfiguration : IEntityTypeConfiguration<ProductImage>
    {
        public void Configure(EntityTypeBuilder<ProductImage> builder)
        {
            builder.HasKey(image => image.Id);
            builder.Property(image => image.Id).ValueGeneratedOnAdd();

            builder.Property(image => image.ProductId).IsRequired();
            builder.Property(image => image.StorageKey).IsRequired();
            builder.Property(image => image.IsPrimary).IsRequired();
            builder.Property(image => image.DisplayOrder).IsRequired();
            builder.Property(image => image.ModerationStatus).IsRequired();
            builder.Property(image => image.RejectionReason).IsRequired(false);

            var relationship = builder.HasOne(image => image.Product)
                .WithMany(product => product.Images)
                .HasForeignKey(image => image.ProductId)
                .IsRequired()
                .OnDelete(DeleteBehavior.Restrict);

            var imagesNavigation = relationship.Metadata.PrincipalToDependent!;
            imagesNavigation.SetField("_images");
            imagesNavigation.SetPropertyAccessMode(PropertyAccessMode.Field);
        }
    }
}
