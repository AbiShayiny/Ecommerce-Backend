using Ecommerce_Backend.Domain.Entities.Supplier;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Ecommerce_Backend.Infrastructure.Configurations.Supplier;

public sealed class SupplierIdentityDocumentScanJobConfiguration
    : IEntityTypeConfiguration<SupplierIdentityDocumentScanJob>
{
    public void Configure(EntityTypeBuilder<SupplierIdentityDocumentScanJob> builder)
    {
        builder.HasKey(job => job.Id);
        builder.Property(job => job.Id).ValueGeneratedOnAdd();
        builder.Property(job => job.SupplierIdentityDocumentId).IsRequired();
        builder.Property(job => job.Status)
            .HasConversion<int>()
            .IsRequired()
            .HasDefaultValue(SupplierIdentityDocumentScanJobStatus.Queued);
        builder.Property(job => job.AttemptCount)
            .IsRequired()
            .HasDefaultValue(0);
        builder.Property(job => job.NextAttemptAtUtc)
            .HasColumnType("datetime2")
            .IsRequired()
            .HasConversion(value => value, value => DateTime.SpecifyKind(value, DateTimeKind.Utc));
        builder.Property(job => job.LeaseId).IsRequired(false);
        builder.Property(job => job.LeaseExpiresAtUtc)
            .HasColumnType("datetime2")
            .IsRequired(false)
            .HasConversion(
                value => value,
                value => value.HasValue
                    ? DateTime.SpecifyKind(value.Value, DateTimeKind.Utc)
                    : value);
        builder.Property(job => job.LastFailureCode)
            .HasMaxLength(64)
            .IsRequired(false);
        builder.Property(job => job.RowVersion)
            .IsRowVersion()
            .IsRequired();

        builder.ToTable(table => table.HasCheckConstraint(
            "CK_SupplierIdentityDocumentScanJob_AttemptCount",
            "[AttemptCount] >= 0"));

        builder.HasIndex(job => job.SupplierIdentityDocumentId)
            .IsUnique()
            .HasDatabaseName("UX_SupplierIdentityDocumentScanJob_SupplierIdentityDocumentId");
        builder.HasIndex(job => new { job.Status, job.NextAttemptAtUtc })
            .HasDatabaseName("IX_SupplierIdentityDocumentScanJob_Status_NextAttemptAtUtc");
        builder.HasIndex(job => new { job.Status, job.LeaseExpiresAtUtc })
            .HasDatabaseName("IX_SupplierIdentityDocumentScanJob_Status_LeaseExpiresAtUtc");
    }
}
