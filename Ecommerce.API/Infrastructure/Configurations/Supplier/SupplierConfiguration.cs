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
            // Existing develop rejections may predate a reason. New rejection paths always require one.
            table.HasCheckConstraint("CK_Suppliers_RejectionReason_ApprovalStatus", """
                [RejectionReason] IS NULL OR
                ([ApprovalStatus] = 3 AND LEN(LTRIM(RTRIM([RejectionReason]))) > 0)
                """);
        });

        builder.HasKey(supplier => supplier.Id);
        builder.Property(supplier => supplier.Id).ValueGeneratedOnAdd();
        builder.Property(supplier => supplier.BusinessName).IsRequired();
        builder.Property(supplier => supplier.OwnerContactName).IsRequired();
        builder.Property(supplier => supplier.Phone).IsRequired();
        builder.Property(supplier => supplier.District).IsRequired();
        builder.Property(supplier => supplier.CompanyDescription).IsRequired(false);
        builder.Property(supplier => supplier.BusinessRegistrationNumber).HasMaxLength(50).IsRequired(false);
        builder.HasIndex(supplier => supplier.BusinessRegistrationNumber).IsUnique();
        builder.Property(supplier => supplier.BusinessType).IsRequired(false);
        builder.Property(supplier => supplier.BusinessOfficialMail).IsRequired(false);
        builder.Property(supplier => supplier.BusinessAddress).HasColumnName("Address").IsRequired();
        builder.Ignore(supplier => supplier.Address);
        builder.Property(supplier => supplier.CityOrTown).IsRequired(false);
        builder.Property(supplier => supplier.OwnerResidentialAddress).IsRequired(false);
        builder.Property(supplier => supplier.OwnerNicNumber).IsRequired(false);
        builder.Property(supplier => supplier.OwnerMobileNumber).IsRequired(false);
        builder.Property(supplier => supplier.CollectionAddress).HasMaxLength(500);
        builder.Property(supplier => supplier.CollectionDistrict).HasMaxLength(100);
        builder.Property(supplier => supplier.CollectionInstructions).HasMaxLength(1000);
        builder.Property(supplier => supplier.CollectionDetailsAttestedAtUtc).HasPrecision(7);
        builder.Property(supplier => supplier.ApprovalStatus).HasConversion<int>().IsRequired();
        builder.Property(supplier => supplier.RejectionReason)
            .HasMaxLength(SupplierEntity.MaximumRejectionReasonLength).IsRequired(false);
        builder.Property(supplier => supplier.RowVersion).IsRowVersion().IsRequired();
        builder.HasIndex(supplier => supplier.ApplicationUserId).IsUnique();
        builder.HasOne(supplier => supplier.ApplicationUser)
            .WithOne()
            .HasForeignKey<SupplierEntity>(supplier => supplier.ApplicationUserId)
            .IsRequired()
            .OnDelete(DeleteBehavior.Restrict);
    }
}
