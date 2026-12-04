using Ecommerce_Backend.Domain.Entities.Supplier;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Ecommerce_Backend.Infrastructure.Configurations.Supplier;

public sealed class SupplierRegistrationOperationDocumentConfiguration : IEntityTypeConfiguration<SupplierRegistrationOperationDocument>
{
    public void Configure(EntityTypeBuilder<SupplierRegistrationOperationDocument> builder)
    {
        builder.HasKey(document => new { document.OperationId, document.DocumentType });
        builder.Property(document => document.OperationId).IsRequired();
        builder.Property(document => document.DocumentType).HasConversion<int>().IsRequired();
        builder.Property(document => document.StorageKey).HasMaxLength(64).IsRequired();
        builder.HasIndex(document => document.StorageKey).IsUnique();

        builder.Property(document => document.ContentLengthBytes).IsRequired(false);
        builder.Property(document => document.ContentSha256).HasColumnType("nvarchar(64)").IsRequired(false);
        builder.Property(document => document.DetectedContentType).IsRequired(false);
        builder.Property(document => document.CompletedAtUtc)
            .HasColumnType("datetime2")
            .IsRequired(false)
            .HasConversion(
                value => value,
                value => value.HasValue ? DateTime.SpecifyKind(value.Value, DateTimeKind.Utc) : (DateTime?)null);

        builder.ToTable(table =>
        {
            table.HasCheckConstraint("CK_SupplierRegistrationOperationDocument_CompletionAllOrNone", """
                ([ContentLengthBytes] IS NULL AND [ContentSha256] IS NULL
                 AND [DetectedContentType] IS NULL AND [CompletedAtUtc] IS NULL)
                OR
                ([ContentLengthBytes] IS NOT NULL AND [ContentSha256] IS NOT NULL
                 AND [DetectedContentType] IS NOT NULL AND [CompletedAtUtc] IS NOT NULL)
                """);
            table.HasCheckConstraint("CK_SupplierRegistrationOperationDocument_ContentLengthBytes",
                "[ContentLengthBytes] IS NULL OR ([ContentLengthBytes] > 0 AND [ContentLengthBytes] <= 5242880)");
            // Binary comparison avoids collation-dependent ranges; DATALENGTH counts trailing spaces too.
            table.HasCheckConstraint("CK_SupplierRegistrationOperationDocument_ContentSha256", """
                [ContentSha256] IS NULL OR
                (DATALENGTH([ContentSha256]) = 128
                 AND [ContentSha256] COLLATE Latin1_General_100_BIN2 NOT LIKE N'%[^0-9A-Fa-f]%')
                """);
            table.HasCheckConstraint("CK_SupplierRegistrationOperationDocument_DetectedContentType", """
                [DetectedContentType] IS NULL OR
                (([DetectedContentType] COLLATE Latin1_General_100_BIN2 = N'image/jpeg'
                  AND DATALENGTH([DetectedContentType]) = DATALENGTH(N'image/jpeg'))
                 OR ([DetectedContentType] COLLATE Latin1_General_100_BIN2 = N'image/png'
                     AND DATALENGTH([DetectedContentType]) = DATALENGTH(N'image/png')))
                """);
        });

        builder.HasOne<SupplierRegistrationOperation>()
            .WithMany()
            .HasForeignKey(document => document.OperationId)
            .IsRequired()
            .OnDelete(DeleteBehavior.Restrict);
    }
}
