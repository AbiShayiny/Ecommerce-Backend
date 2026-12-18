using Ecommerce_Backend.Domain.Entities.Settlement;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using OrderEntity = Ecommerce_Backend.Domain.Entities.Order.Order;
using SupplierEntity = Ecommerce_Backend.Domain.Entities.Supplier.Supplier;
using SettlementEntity = Ecommerce_Backend.Domain.Entities.Settlement.Settlement;

namespace Ecommerce_Backend.Infrastructure.Configurations.Settlement;

public sealed class SettlementConfiguration : IEntityTypeConfiguration<SettlementEntity>
{
    public void Configure(EntityTypeBuilder<SettlementEntity> builder)
    {
        builder.ToTable("Settlements", "dbo", table =>
        {
            table.HasCheckConstraint("CK_Settlements_Status", "[Status] IN (1, 2, 3, 4)");
            table.HasCheckConstraint("CK_Settlements_Amounts",
                "[OrderAmount] >= 0 AND [CommissionAmount] >= 0 AND [NetAmount] >= 0");
            table.HasCheckConstraint("CK_Settlements_Commission",
                "[CommissionAmount] = ROUND([OrderAmount] * 0.05, 2) AND [NetAmount] = [OrderAmount] - [CommissionAmount]");
            table.HasCheckConstraint("CK_Settlements_StatusDates", ""
                + "([Status] = 1 AND [ApprovedAtUtc] IS NULL AND [RejectedAtUtc] IS NULL AND [PaidAtUtc] IS NULL) OR "
                + "([Status] = 2 AND [ApprovedAtUtc] IS NOT NULL AND [RejectedAtUtc] IS NULL AND [PaidAtUtc] IS NULL) OR "
                + "([Status] = 3 AND [ApprovedAtUtc] IS NOT NULL AND [RejectedAtUtc] IS NULL AND [PaidAtUtc] IS NOT NULL) OR "
                + "([Status] = 4 AND [ApprovedAtUtc] IS NULL AND [RejectedAtUtc] IS NOT NULL AND [PaidAtUtc] IS NULL)");
        });

        builder.HasKey(settlement => settlement.Id);
        builder.Property(settlement => settlement.Id).ValueGeneratedNever();
        builder.Property(settlement => settlement.OrderAmount).HasPrecision(18, 2);
        builder.Property(settlement => settlement.CommissionAmount).HasPrecision(18, 2);
        builder.Property(settlement => settlement.NetAmount).HasPrecision(18, 2);
        builder.Property(settlement => settlement.Currency).HasMaxLength(3).IsUnicode(false).IsRequired();
        builder.Property(settlement => settlement.Status).HasConversion<int>().IsRequired();
        builder.Property(settlement => settlement.CreatedAtUtc).HasPrecision(7);
        builder.Property(settlement => settlement.ApprovedAtUtc).HasPrecision(7);
        builder.Property(settlement => settlement.RejectedAtUtc).HasPrecision(7);
        builder.Property(settlement => settlement.PaidAtUtc).HasPrecision(7);
        builder.Property(settlement => settlement.RowVersion).IsRowVersion().IsRequired();
        builder.HasIndex(settlement => settlement.OrderId).IsUnique();
        builder.HasIndex(settlement => new { settlement.SupplierId, settlement.Status });
        builder.HasOne<OrderEntity>().WithOne().HasForeignKey<SettlementEntity>(settlement => settlement.OrderId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<SupplierEntity>().WithMany().HasForeignKey(settlement => settlement.SupplierId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
