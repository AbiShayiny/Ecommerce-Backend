using Ecommerce_Backend.Domain.Entities.Identity;
using Ecommerce_Backend.Domain.Entities.Review;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Ecommerce_Backend.Domain.Enums.Review;
using ProductEntity = Ecommerce_Backend.Domain.Entities.Product.Product;
using ReviewEntity = Ecommerce_Backend.Domain.Entities.Review.Review;

namespace Ecommerce_Backend.Infrastructure.Configurations.Review;

public sealed class ReviewConfiguration : IEntityTypeConfiguration<ReviewEntity>
{
    public void Configure(EntityTypeBuilder<ReviewEntity> builder)
    {
        builder.ToTable("Reviews", "dbo", table =>
        {
            table.HasCheckConstraint("CK_Reviews_Rating", "[Rating] BETWEEN 1 AND 5");
            table.HasCheckConstraint("CK_Reviews_ModerationStatus", "[ModerationStatus] BETWEEN 1 AND 4");
        });
        builder.HasKey(review => review.Id);
        builder.Property(review => review.Id).ValueGeneratedOnAdd();
        builder.Property(review => review.Comment).HasMaxLength(1000);
        builder.Property(review => review.ModerationReason).HasMaxLength(1000);
        builder.Property(review => review.ModerationStatus).HasConversion<int>().HasDefaultValue(ReviewModerationStatus.Approved).IsRequired();
        builder.Property(review => review.CreatedAtUtc).HasPrecision(7).IsRequired();
        builder.Property(review => review.UpdatedAtUtc).HasPrecision(7).IsRequired();
        builder.Property(review => review.ModeratedAtUtc).HasPrecision(7);
        builder.Property(review => review.RowVersion).IsRowVersion().IsConcurrencyToken();
        builder.HasIndex(review => new { review.OrderId, review.ProductId }).IsUnique();
        builder.HasIndex(review => new { review.ProductId, review.ModerationStatus, review.CreatedAtUtc });
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(review => review.BuyerUserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ProductEntity>().WithMany().HasForeignKey(review => review.ProductId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Ecommerce_Backend.Domain.Entities.Order.Order>().WithMany().HasForeignKey(review => review.OrderId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(review => review.ModeratedByAdminUserId).OnDelete(DeleteBehavior.Restrict);
    }
}
