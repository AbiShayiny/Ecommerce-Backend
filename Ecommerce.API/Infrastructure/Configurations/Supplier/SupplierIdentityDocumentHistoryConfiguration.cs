using Ecommerce_Backend.Domain.Entities.Supplier;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SupplierEntity = Ecommerce_Backend.Domain.Entities.Supplier.Supplier;

namespace Ecommerce_Backend.Infrastructure.Configurations.Supplier;

public sealed class SupplierIdentityDocumentHistoryConfiguration
    : IEntityTypeConfiguration<SupplierIdentityDocumentHistory>
{
    public void Configure(EntityTypeBuilder<SupplierIdentityDocumentHistory> builder)
    {
        builder.ToTable("SupplierIdentityDocumentHistory");
        builder.HasKey(history => history.Id);
        builder.Property(history => history.Id).ValueGeneratedOnAdd();
        builder.Property(history => history.SupplierId).IsRequired();
        builder.Property(history => history.SupplierIdentityDocumentId).IsRequired();
        builder.Property(history => history.ReapplicationOperationId).IsRequired();
        builder.Property(history => history.DocumentType).HasConversion<int>().IsRequired();
        builder.Property(history => history.StorageKey).HasMaxLength(64).IsRequired();
        builder.Property(history => history.DetectedContentType).HasMaxLength(32).IsRequired();
        builder.Property(history => history.SizeBytes).IsRequired();
        builder.Property(history => history.ContentSha256).HasColumnType("nvarchar(64)").HasMaxLength(64);
        builder.Property(history => history.UploadedAtUtc)
            .HasColumnType("datetime2").IsRequired()
            .HasConversion(value => value, value => DateTime.SpecifyKind(value, DateTimeKind.Utc));
        builder.Property(history => history.ScanStatus).HasConversion<int>().IsRequired();
        builder.Property(history => history.ScanJobStatus).HasConversion<int>();
        builder.Property(history => history.ScanAttemptCount).IsRequired(false);
        builder.Property(history => history.ScanFailureCode).HasMaxLength(64).IsRequired(false);
        builder.Property(history => history.SupersededAtUtc)
            .HasColumnType("datetime2").IsRequired()
            .HasConversion(value => value, value => DateTime.SpecifyKind(value, DateTimeKind.Utc));

        builder.HasOne<SupplierEntity>().WithMany()
            .HasForeignKey(history => history.SupplierId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<SupplierIdentityDocument>().WithMany()
            .HasForeignKey(history => history.SupplierIdentityDocumentId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<SupplierRegistrationOperation>().WithMany()
            .HasForeignKey(history => history.ReapplicationOperationId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(history => new { history.ReapplicationOperationId, history.DocumentType }).IsUnique();
        builder.HasIndex(history => new { history.SupplierIdentityDocumentId, history.SupersededAtUtc });
    }
}
