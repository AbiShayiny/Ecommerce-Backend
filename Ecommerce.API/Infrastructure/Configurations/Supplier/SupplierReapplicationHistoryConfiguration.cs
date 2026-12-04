using Ecommerce_Backend.Domain.Entities.Supplier;
using Ecommerce_Backend.Domain.Enums.Supplier;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SupplierEntity = Ecommerce_Backend.Domain.Entities.Supplier.Supplier;

namespace Ecommerce_Backend.Infrastructure.Configurations.Supplier;

public sealed class SupplierReapplicationHistoryConfiguration
    : IEntityTypeConfiguration<SupplierReapplicationHistory>
{
    public void Configure(EntityTypeBuilder<SupplierReapplicationHistory> builder)
    {
        builder.ToTable("SupplierReapplicationHistory", table =>
            table.HasCheckConstraint("CK_SupplierReapplicationHistory_RejectedToPending", "[PreviousApprovalStatus] = 3 AND [ResultingApprovalStatus] = 1"));
        builder.HasKey(history => history.Id);
        builder.Property(history => history.Id).ValueGeneratedOnAdd();
        builder.Property(history => history.SupplierId).IsRequired();
        builder.Property(history => history.OperationId).IsRequired();
        builder.Property(history => history.PreviousApprovalStatus).HasConversion<int>().IsRequired();
        builder.Property(history => history.ResultingApprovalStatus).HasConversion<int>().IsRequired();
        builder.Property(history => history.PreviousRejectionReason)
            .HasMaxLength(SupplierEntity.MaximumRejectionReasonLength)
            .IsRequired(false);
        builder.Property(history => history.ReappliedAtUtc)
            .HasColumnType("datetime2")
            .IsRequired()
            .HasConversion(value => value, value => DateTime.SpecifyKind(value, DateTimeKind.Utc));

        builder.HasOne<SupplierEntity>().WithMany()
            .HasForeignKey(history => history.SupplierId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<SupplierRegistrationOperation>().WithMany()
            .HasForeignKey(history => history.OperationId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(history => history.OperationId).IsUnique();
        builder.HasIndex(history => new { history.SupplierId, history.ReappliedAtUtc });
    }
}
