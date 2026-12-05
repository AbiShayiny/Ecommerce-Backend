using Ecommerce_Backend.Domain.Entities.Order;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ReviewEntity = Ecommerce_Backend.Domain.Entities.Review.Review;

namespace Ecommerce_Backend.Infrastructure.Configurations.Review;

public sealed class ReviewConfiguration : IEntityTypeConfiguration<ReviewEntity>
{
    public void Configure(EntityTypeBuilder<ReviewEntity> builder)
    {
        builder.ToTable("Reviews", "dbo", table => table.HasCheckConstraint(
            "CK_Reviews_Rating", $"[Rating] BETWEEN {ReviewEntity.MinimumRating} AND {ReviewEntity.MaximumRating}"));
        builder.HasKey(review => review.Id);
        builder.Property(review => review.Comment).HasMaxLength(ReviewEntity.MaximumCommentLength);
        builder.HasOne<OrderItem>().WithOne()
            .HasForeignKey<ReviewEntity>(review => new { review.OrderId, review.ProductId })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(review => new { review.ProductId, review.CreatedAtUtc, review.Id })
            .IsDescending(false, true, true)
            .IncludeProperties(review => review.Rating);
    }
}
