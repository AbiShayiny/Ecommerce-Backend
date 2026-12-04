using Ecommerce_Backend.Domain.Entities.Supplier;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using CategoryEntity = Ecommerce_Backend.Domain.Entities.Category.Category;
using SupplierEntity = Ecommerce_Backend.Domain.Entities.Supplier.Supplier;

namespace Ecommerce_Backend.Infrastructure.Configurations.Supplier;

public sealed class SupplierCategoryConfiguration : IEntityTypeConfiguration<SupplierCategory>
{
    public void Configure(EntityTypeBuilder<SupplierCategory> builder)
    {
        builder.HasKey(association => new { association.SupplierId, association.CategoryId });

        builder.HasOne<SupplierEntity>()
            .WithMany()
            .HasForeignKey(association => association.SupplierId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<CategoryEntity>()
            .WithMany()
            .HasForeignKey(association => association.CategoryId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(association => association.CategoryId);
    }
}
