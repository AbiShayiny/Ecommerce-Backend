using Ecommerce_Backend.Domain.Entities.Identity;
using Ecommerce_Backend.Domain.Entities.Supplier;
using Ecommerce_Backend.Domain.Enums.Supplier;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SupplierEntity = Ecommerce_Backend.Domain.Entities.Supplier.Supplier;

namespace Ecommerce_Backend.Infrastructure.Configurations.Supplier;

public sealed class SupplierReviewHistoryConfiguration : IEntityTypeConfiguration<SupplierReviewHistory>
{
    public void Configure(EntityTypeBuilder<SupplierReviewHistory> builder)
    {
        builder.HasKey(review => review.Id);
        builder.Property(review => review.Id).ValueGeneratedOnAdd();
        builder.Property(review => review.SupplierId).IsRequired();
        builder.Property(review => review.PreviousApprovalStatus).HasConversion<int>().IsRequired();
        builder.Property(review => review.ResultingApprovalStatus).HasConversion<int>().IsRequired();
        builder.Property(review => review.RejectionReason)
            .HasMaxLength(SupplierReviewHistory.MaximumRejectionReasonLength)
            .IsRequired(false);
        builder.Property(review => review.ReviewedByAdminId).IsRequired();
        builder.Property(review => review.ReviewedAtUtc)
            .HasColumnType("datetime2")
            .IsRequired()
            .HasConversion(value => value, value => DateTime.SpecifyKind(value, DateTimeKind.Utc));

        builder.ToTable(table => table.HasCheckConstraint("CK_SupplierReviewHistory_ValidTransition", """
            ([PreviousApprovalStatus] = 1 AND [ResultingApprovalStatus] = 2 AND [RejectionReason] IS NULL)
            OR
            ([PreviousApprovalStatus] = 1 AND [ResultingApprovalStatus] = 3
                AND [RejectionReason] IS NOT NULL AND LEN(LTRIM(RTRIM([RejectionReason]))) > 0)
            """));

        builder.HasOne<SupplierEntity>()
            .WithMany()
            .HasForeignKey(review => review.SupplierId)
            .IsRequired()
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(review => review.ReviewedByAdminId)
            .IsRequired()
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<SupplierApprovalAudit>()
            .WithMany()
            .HasForeignKey(review => review.SupplierApprovalAuditId)
            .IsRequired(false)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(review => new { review.SupplierId, review.ReviewedAtUtc });
        builder.HasIndex(review => review.ReviewedByAdminId);
        builder.HasIndex(review => review.SupplierApprovalAuditId)
            .IsUnique()
            .HasFilter("[SupplierApprovalAuditId] IS NOT NULL");
    }
}
