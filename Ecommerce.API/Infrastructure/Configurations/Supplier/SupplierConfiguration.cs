using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SupplierEntity = Ecommerce_Backend.Domain.Entities.Supplier.Supplier;

namespace Ecommerce_Backend.Infrastructure.Configurations.Supplier;

public sealed class SupplierConfiguration : IEntityTypeConfiguration<SupplierEntity>
{
    public void Configure(EntityTypeBuilder<SupplierEntity> builder)
    {
        builder.ToTable("Suppliers", table =>
        {
            table.HasCheckConstraint("CK_Suppliers_CollectionAttestation", """
                ([CollectionAddress] IS NULL AND [CollectionDistrict] IS NULL AND [CollectionDetailsAttestedAtUtc] IS NULL)
                OR ([CollectionAddress] IS NOT NULL AND [CollectionDistrict] IS NOT NULL AND [CollectionDetailsAttestedAtUtc] IS NOT NULL)
                """);
            table.HasCheckConstraint("CK_Suppliers_CollectionInstructions",
                "[CollectionInstructions] IS NULL OR ([CollectionAddress] IS NOT NULL AND [CollectionDistrict] IS NOT NULL AND [CollectionDetailsAttestedAtUtc] IS NOT NULL)");
        });
        builder.HasKey(supplier => supplier.Id);
        builder.Property(supplier => supplier.Id).ValueGeneratedOnAdd();

        builder.Property(supplier => supplier.BusinessName).IsRequired();
        builder.Property(supplier => supplier.OwnerContactName).IsRequired();
        builder.Property(supplier => supplier.Phone).IsRequired();
        builder.Property(supplier => supplier.District).IsRequired();
        builder.Property(supplier => supplier.Address).IsRequired();
        builder.Property(supplier => supplier.CollectionAddress).HasMaxLength(500);
        builder.Property(supplier => supplier.CollectionDistrict).HasMaxLength(100);
        builder.Property(supplier => supplier.CollectionInstructions).HasMaxLength(1000);
        builder.Property(supplier => supplier.CollectionDetailsAttestedAtUtc).HasPrecision(7);
        builder.Property(supplier => supplier.ApprovalStatus).IsRequired();

        builder.HasIndex(supplier => supplier.ApplicationUserId).IsUnique();
        builder.HasOne(supplier => supplier.ApplicationUser)
            .WithOne()
            .HasForeignKey<SupplierEntity>(supplier => supplier.ApplicationUserId)
            .IsRequired()
            .OnDelete(DeleteBehavior.Restrict);
    }
}
