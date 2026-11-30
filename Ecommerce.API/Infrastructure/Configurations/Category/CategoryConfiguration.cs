using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using CategoryEntity = Ecommerce_Backend.Domain.Entities.Category.Category;

namespace Ecommerce_Backend.Infrastructure.Configurations.Category;

public sealed class CategoryConfiguration : IEntityTypeConfiguration<CategoryEntity>
{
    public void Configure(EntityTypeBuilder<CategoryEntity> builder)
    {
        builder.ToTable("Categories");
        builder.HasKey(category => category.Id);
        builder.Property(category => category.Id).ValueGeneratedOnAdd();
        builder.Property(category => category.Code).HasMaxLength(64).IsRequired();
        builder.HasIndex(category => category.Code).IsUnique();
        builder.Property(category => category.Name).HasMaxLength(200).IsRequired();
        builder.Property(category => category.RowVersion).IsRowVersion();
        builder.HasOne<CategoryEntity>().WithMany()
            .HasForeignKey(category => category.ParentId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
