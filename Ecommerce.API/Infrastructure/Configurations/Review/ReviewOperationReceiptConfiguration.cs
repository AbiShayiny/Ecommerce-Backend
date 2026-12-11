using Ecommerce_Backend.Domain.Entities.Review;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Ecommerce_Backend.Infrastructure.Configurations.Review;

public sealed class ReviewOperationReceiptConfiguration : IEntityTypeConfiguration<ReviewOperationReceipt>
{
    public void Configure(EntityTypeBuilder<ReviewOperationReceipt> builder)
    {
        builder.ToTable("ReviewOperationReceipts");
        builder.HasKey(receipt => receipt.OperationId);
        builder.Property(receipt => receipt.OperationId).ValueGeneratedNever();
        builder.Property(receipt => receipt.RequestHash).HasColumnType("binary(32)").IsRequired();
        builder.Property(receipt => receipt.Action).HasMaxLength(6).IsUnicode(false).IsRequired();
        builder.HasIndex(receipt => new { receipt.BuyerUserId, receipt.OrderId, receipt.ProductId });
    }
}
