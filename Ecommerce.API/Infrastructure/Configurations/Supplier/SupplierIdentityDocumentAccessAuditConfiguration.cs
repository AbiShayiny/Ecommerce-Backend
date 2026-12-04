using Ecommerce_Backend.Domain.Entities.Supplier;
using Ecommerce_Backend.Domain.Entities.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SupplierEntity = Ecommerce_Backend.Domain.Entities.Supplier.Supplier;

namespace Ecommerce_Backend.Infrastructure.Configurations.Supplier;

public sealed class SupplierIdentityDocumentAccessAuditConfiguration
    : IEntityTypeConfiguration<SupplierIdentityDocumentAccessAudit>
{
    public void Configure(EntityTypeBuilder<SupplierIdentityDocumentAccessAudit> builder)
    {
        builder.ToTable("SupplierIdentityDocumentAccessAudit");
        builder.HasKey(audit => audit.Id);
        builder.Property(audit => audit.Id).ValueGeneratedOnAdd();
        builder.Property(audit => audit.SupplierId).IsRequired();
        builder.Property(audit => audit.DocumentType).HasConversion<int>().IsRequired();
        builder.Property(audit => audit.AccessedByAdminId).IsRequired();
        builder.Property(audit => audit.AccessedAtUtc)
            .HasColumnType("datetime2")
            .IsRequired()
            .HasConversion(value => value, value => DateTime.SpecifyKind(value, DateTimeKind.Utc));

        builder.HasOne<SupplierEntity>()
            .WithMany()
            .HasForeignKey(audit => audit.SupplierId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(audit => audit.AccessedByAdminId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(audit => new { audit.SupplierId, audit.AccessedAtUtc });
        builder.HasIndex(audit => new { audit.AccessedByAdminId, audit.AccessedAtUtc });
    }
}
