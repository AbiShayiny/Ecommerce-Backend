using Ecommerce_Backend.Domain.Entities.Bidding;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Ecommerce_Backend.Infrastructure.Configurations.Bidding;

public sealed class BiddingOperationReceiptConfiguration : IEntityTypeConfiguration<BiddingOperationReceipt>
{
    public void Configure(EntityTypeBuilder<BiddingOperationReceipt> builder)
    {
        builder.ToTable("BiddingOperationReceipts");
        builder.HasKey(receipt => receipt.OperationId);
        builder.Property(receipt => receipt.OperationId).ValueGeneratedNever();
        builder.Property(receipt => receipt.RequestHash).HasColumnType("binary(32)").IsRequired();
        builder.Property(receipt => receipt.Action).HasMaxLength(16).IsUnicode(false).IsRequired();
        builder.Property(receipt => receipt.ResponseJson).HasColumnType("nvarchar(max)");
        builder.HasIndex(receipt => new { receipt.SupplierUserId, receipt.BiddingRequestId });
        builder.HasIndex(receipt => new { receipt.BuyerUserId, receipt.BiddingRequestId });
    }
}
