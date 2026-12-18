using Ecommerce_Backend.Domain.Entities.Identity;
using Ecommerce_Backend.Domain.Entities.Product;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Ecommerce_Backend.Infrastructure.Configurations.Product;

public sealed class ProductImageModerationAuditConfiguration
    : IEntityTypeConfiguration<ProductImageModerationAudit>
{
    public void Configure(EntityTypeBuilder<ProductImageModerationAudit> builder)
    {
        builder.ToTable("ProductImageModerationAudits", "dbo");
        builder.HasKey(audit => audit.Id);
        builder.Property(audit => audit.Id).ValueGeneratedNever();
        builder.Property(audit => audit.Reason).HasMaxLength(1000).IsRequired(false);
        builder.Property(audit => audit.OccurredAtUtc).IsRequired();

        builder.HasOne<ProductImage>(audit => audit.ProductImage)
            .WithMany()
            .HasForeignKey(audit => audit.ProductImageId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<ApplicationUser>(audit => audit.AdminUser)
            .WithMany()
            .HasForeignKey(audit => audit.AdminUserId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(audit => audit.ProductImageId);
        builder.HasIndex(audit => audit.AdminUserId);
        builder.HasIndex(audit => new { audit.ProductImageId, audit.OccurredAtUtc });
    }
}
