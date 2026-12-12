using Ecommerce_Backend.Domain.Entities.Promotion;
using Ecommerce_Backend.Domain.Enums.Promotion;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Ecommerce_Backend.Infrastructure.Configurations.Promotion;

public sealed class SponsoredPromotionConfiguration : IEntityTypeConfiguration<SponsoredPromotion>
{
    public void Configure(EntityTypeBuilder<SponsoredPromotion> builder)
    {
        builder.HasKey(item => item.Id);
        builder.Property(item => item.PlanId).IsRequired().HasMaxLength(64);
        builder.Property(item => item.PlanName).IsRequired().HasMaxLength(120);
        builder.Property(item => item.Price).HasPrecision(18, 2).IsRequired();
        builder.Property(item => item.PaymentStatus).HasConversion<int>().IsRequired();
        builder.Property(item => item.Status).HasConversion<int>().IsRequired();
        builder.Property(item => item.PaymentMethod).HasMaxLength(100);
        builder.Property(item => item.PaymentReference).HasMaxLength(200);
        builder.Property(item => item.PaymentReceiptName).HasMaxLength(255);
        builder.Property(item => item.RejectionReason).HasMaxLength(1000);
        builder.HasIndex(item => new { item.Status, item.StartAtUtc, item.EndAtUtc });
        builder.HasIndex(item => new { item.SupplierId, item.ProductId, item.Status });
        builder.HasOne<Ecommerce_Backend.Domain.Entities.Supplier.Supplier>()
            .WithMany().HasForeignKey(item => item.SupplierId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Ecommerce_Backend.Domain.Entities.Product.Product>()
            .WithMany().HasForeignKey(item => item.ProductId).OnDelete(DeleteBehavior.Restrict);
    }
}
