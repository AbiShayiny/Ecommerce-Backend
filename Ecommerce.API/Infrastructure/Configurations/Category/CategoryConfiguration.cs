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
        builder.Property(category => category.Name)
            .HasColumnType("nvarchar(200)")
            .UseCollation("Latin1_General_100_CI_AS_SC")
            .HasMaxLength(200)
            .IsRequired();
        builder.HasIndex(category => category.Name).IsUnique();
        builder.Property(category => category.Description).IsRequired(false);
        builder.Property(category => category.IsActive).HasDefaultValue(true).IsRequired();
        builder.Property(category => category.RowVersion).IsRowVersion().IsRequired();
        builder.Ignore(category => category.ParentCategoryId);
        builder.HasOne(category => category.ParentCategory)
            .WithMany(category => category.Subcategories)
            .HasForeignKey(category => category.ParentId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(category => category.ParentId);
    }
}
