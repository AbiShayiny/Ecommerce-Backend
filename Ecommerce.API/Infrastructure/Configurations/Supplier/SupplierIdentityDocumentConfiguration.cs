using Ecommerce_Backend.Domain.Entities.Supplier;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SupplierEntity = Ecommerce_Backend.Domain.Entities.Supplier.Supplier;

namespace Ecommerce_Backend.Infrastructure.Configurations.Supplier;

public sealed class SupplierIdentityDocumentConfiguration : IEntityTypeConfiguration<SupplierIdentityDocument>
{
    public void Configure(EntityTypeBuilder<SupplierIdentityDocument> builder)
    {
        builder.HasKey(document => document.Id);
        builder.Property(document => document.Id).ValueGeneratedOnAdd();
        builder.Property(document => document.SupplierId).IsRequired();
        builder.Property(document => document.DocumentType).HasConversion<int>().IsRequired();
        builder.Property(document => document.StorageKey).IsRequired();
        builder.Property(document => document.DetectedContentType).IsRequired();
        builder.Property(document => document.SizeBytes).IsRequired();
        builder.Property(document => document.ContentSha256)
            .HasColumnType("nvarchar(64)")
            .HasMaxLength(64)
            .IsRequired(false);
        builder.Property(document => document.UploadedAtUtc)
            .HasColumnType("datetime2")
            .IsRequired()
            .HasConversion(
                value => value,
                value => DateTime.SpecifyKind(value, DateTimeKind.Utc));
        builder.Property(document => document.ScanStatus)
            .HasConversion<int>()
            .IsRequired()
            .HasDefaultValue(SupplierIdentityDocumentScanStatus.Pending);

        builder.HasOne<SupplierEntity>()
            .WithMany()
            .HasForeignKey(document => document.SupplierId)
            .IsRequired()
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(document => new { document.SupplierId, document.DocumentType }).IsUnique();

        builder.ToTable(table => table.HasCheckConstraint("CK_SupplierIdentityDocument_ContentSha256", """
            [ContentSha256] IS NULL OR
            (DATALENGTH([ContentSha256]) = 128
             AND [ContentSha256] COLLATE Latin1_General_100_BIN2 NOT LIKE N'%[^0-9A-Fa-f]%')
            """));

        builder.HasOne(document => document.ScanJob)
            .WithOne(job => job.SupplierIdentityDocument)
            .HasForeignKey<SupplierIdentityDocumentScanJob>(job => job.SupplierIdentityDocumentId)
            .IsRequired()
            .OnDelete(DeleteBehavior.Restrict);
    }
}
