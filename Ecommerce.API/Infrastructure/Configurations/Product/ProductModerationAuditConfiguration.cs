using Ecommerce_Backend.Domain.Entities.Identity;
using Ecommerce_Backend.Domain.Entities.Product;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ProductEntity = Ecommerce_Backend.Domain.Entities.Product.Product;

namespace Ecommerce_Backend.Infrastructure.Configurations.Product;

public sealed class ProductModerationAuditConfiguration : IEntityTypeConfiguration<ProductModerationAudit>
{
    public void Configure(EntityTypeBuilder<ProductModerationAudit> builder)
    {
        builder.ToTable("ProductModerationAudits", "dbo");
        builder.HasKey(audit => audit.Id);
        builder.Property(audit => audit.Id).ValueGeneratedNever();

        builder.HasOne<ProductEntity>()
            .WithMany()
            .HasForeignKey(audit => audit.ProductId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(audit => audit.ActorUserId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
