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
        builder.Property(supplier => supplier.CompanyDescription).IsRequired(false);
        builder.Property(supplier => supplier.BusinessRegistrationNumber).IsRequired().HasMaxLength(50);
        builder.HasIndex(supplier => supplier.BusinessRegistrationNumber).IsUnique().HasFilter(null);
        builder.Property(supplier => supplier.BusinessType).IsRequired();
        builder.Property(supplier => supplier.BusinessOfficialMail).IsRequired();
        builder.Property(supplier => supplier.BusinessAddress).IsRequired();
        builder.Property(supplier => supplier.CityOrTown).IsRequired();
        builder.Property(supplier => supplier.OwnerResidentialAddress).IsRequired();
        builder.Property(supplier => supplier.OwnerNicNumber).IsRequired();
        builder.Property(supplier => supplier.OwnerMobileNumber).IsRequired();
        builder.Property(supplier => supplier.ApprovalStatus).HasConversion<int>().IsRequired();
        builder.Property(supplier => supplier.RejectionReason)
            .HasMaxLength(SupplierEntity.MaximumRejectionReasonLength)
            .IsRequired(false);
        builder.Property(supplier => supplier.RowVersion).IsRowVersion().IsRequired();

        builder.ToTable(table =>
            table.HasCheckConstraint("CK_Supplier_RejectionReason_ApprovalStatus", """
                ([ApprovalStatus] = 3 AND [RejectionReason] IS NOT NULL
                    AND LEN(LTRIM(RTRIM([RejectionReason]))) > 0)
                OR
                ([ApprovalStatus] <> 3 AND [RejectionReason] IS NULL)
                """));

        builder.HasIndex(supplier => supplier.ApplicationUserId).IsUnique();
        builder.HasOne(supplier => supplier.ApplicationUser)
            .WithOne()
            .HasForeignKey<SupplierEntity>(supplier => supplier.ApplicationUserId)
            .IsRequired()
            .OnDelete(DeleteBehavior.Restrict);
    }
}
