using Ecommerce_Backend.Domain.Entities.Bidding;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SupplierEntity = Ecommerce_Backend.Domain.Entities.Supplier.Supplier;

namespace Ecommerce_Backend.Infrastructure.Configurations.Bidding;

public sealed class SupplierBidConfiguration : IEntityTypeConfiguration<SupplierBid>
{
    public void Configure(EntityTypeBuilder<SupplierBid> builder)
    {
        builder.ToTable("SupplierBids", "dbo", table =>
        {
            table.HasCheckConstraint("CK_SupplierBids_Amounts", "[TotalAmount] > 0 AND [CurrentRevisionNumber] > 0");
            table.HasCheckConstraint("CK_SupplierBids_Withdrawal", """
                ([Status] = 0 AND [WithdrawnAtUtc] IS NULL AND [WithdrawalReason] IS NULL)
                OR ([Status] = 1 AND [WithdrawnAtUtc] IS NOT NULL AND [WithdrawnAtUtc] >= [CreatedAtUtc]
                    AND [WithdrawalReason] IS NOT NULL AND LEN(LTRIM(RTRIM([WithdrawalReason]))) > 0)
                """);
        });
        builder.Property(bid => bid.TotalAmount).HasPrecision(18, 2);
        builder.Property(bid => bid.Terms).HasMaxLength(SupplierBid.TermsLimit);
        builder.Property(bid => bid.WithdrawalReason).HasMaxLength(SupplierBid.ReasonLimit);
        builder.Property(bid => bid.RowVersion).IsRowVersion().IsRequired();
        builder.HasOne(bid => bid.Request).WithMany().HasForeignKey(bid => bid.BiddingRequestId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<SupplierEntity>().WithMany().HasForeignKey(bid => bid.SupplierId).OnDelete(DeleteBehavior.Restrict);
        builder.HasMany(bid => bid.Items).WithOne().HasForeignKey(item => item.SupplierBidId).OnDelete(DeleteBehavior.Restrict);
        builder.HasMany(bid => bid.Revisions).WithOne().HasForeignKey(revision => revision.SupplierBidId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(bid => new { bid.BiddingRequestId, bid.SupplierId }).IsUnique();
        builder.HasIndex(bid => new { bid.BiddingRequestId, bid.Status });
        builder.HasIndex(bid => new { bid.SupplierId, bid.CreatedAtUtc, bid.Id }).IsDescending(false, true, true);
    }
}
