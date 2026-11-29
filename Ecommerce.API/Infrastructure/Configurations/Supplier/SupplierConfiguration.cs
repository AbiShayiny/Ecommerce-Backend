using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SupplierEntity = Ecommerce_Backend.Domain.Entities.Supplier.Supplier;

namespace Ecommerce_Backend.Infrastructure.Configurations.Supplier;

public sealed class SupplierConfiguration : IEntityTypeConfiguration<SupplierEntity>
{
    public void Configure(EntityTypeBuilder<SupplierEntity> builder)
    {
        builder.HasKey(supplier => supplier.Id);
        builder.Property(supplier => supplier.Id).ValueGeneratedOnAdd();

        builder.Property(supplier => supplier.BusinessName).IsRequired();
        builder.Property(supplier => supplier.OwnerContactName).IsRequired();
        builder.Property(supplier => supplier.Phone).IsRequired();
        builder.Property(supplier => supplier.District).IsRequired();
        builder.Property(supplier => supplier.Address).IsRequired();
        builder.Property(supplier => supplier.ApprovalStatus).IsRequired();

        builder.HasIndex(supplier => supplier.ApplicationUserId).IsUnique();
        builder.HasOne(supplier => supplier.ApplicationUser)
            .WithOne()
            .HasForeignKey<SupplierEntity>(supplier => supplier.ApplicationUserId)
            .IsRequired()
            .OnDelete(DeleteBehavior.Restrict);
    }
}
