using Ecommerce_Backend.Domain.Entities.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using OrderEntity = Ecommerce_Backend.Domain.Entities.Order.Order;
using SupplierEntity = Ecommerce_Backend.Domain.Entities.Supplier.Supplier;

namespace Ecommerce_Backend.Infrastructure.Configurations.Order;

public sealed class OrderConfiguration : IEntityTypeConfiguration<OrderEntity>
{
    public void Configure(EntityTypeBuilder<OrderEntity> builder)
    {
        builder.ToTable("Orders", "dbo", table =>
        {
            table.HasCheckConstraint("CK_Orders_PickupEnrollment", """
                [IsPickupEnrolled] = 1
                OR ([PickupCollectionAddress] IS NULL AND [PickupCollectionDistrict] IS NULL
                    AND [PickupCollectionInstructions] IS NULL AND [ReadyAtUtc] IS NULL AND [CollectedAtUtc] IS NULL)
                """);
            table.HasCheckConstraint("CK_Orders_PickupSnapshot", """
                ([PickupCollectionAddress] IS NOT NULL AND [PickupCollectionDistrict] IS NOT NULL)
                OR ([PickupCollectionAddress] IS NULL AND [PickupCollectionDistrict] IS NULL
                    AND [PickupCollectionInstructions] IS NULL AND [ReadyAtUtc] IS NULL)
                """);
            table.HasCheckConstraint("CK_Orders_FulfillmentTimestamps", """
                ([PreparingAtUtc] IS NULL OR ([IsPickupEnrolled] = 1
                    AND ([CreatedAtUtc] IS NULL OR [PreparingAtUtc] >= [CreatedAtUtc])
                    AND ([ReadyAtUtc] IS NULL OR [ReadyAtUtc] >= [PreparingAtUtc])))
                AND ([CreatedAtUtc] IS NULL OR [ReadyAtUtc] IS NULL OR [ReadyAtUtc] >= [CreatedAtUtc])
                """);
            table.HasCheckConstraint("CK_Orders_PickupTimestamps",
                "[CollectedAtUtc] IS NULL OR ([ReadyAtUtc] IS NOT NULL AND [CollectedAtUtc] >= [ReadyAtUtc])");
            table.HasCheckConstraint("CK_Orders_BiddingAwardKey",
                "[BiddingAwardKey] = ISNULL([BiddingAwardId], CONVERT(bigint, 0))");
            table.HasCheckConstraint("CK_Orders_BiddingSource",
                "[BiddingAwardId] IS NULL OR ([BiddingAwardId] > 0 AND [CheckoutKey] IS NULL AND [IsPickupEnrolled] = 1)");
        });
        builder.HasKey(order => order.Id);
        builder.Property(order => order.Id).ValueGeneratedNever();
        builder.Property(order => order.Total).HasPrecision(18, 2);
        builder.Property(order => order.Currency).IsRequired().HasMaxLength(3).IsUnicode(false);
        builder.Property(order => order.IsPickupEnrolled).HasDefaultValue(false);
        builder.Property(order => order.PickupCollectionAddress).HasMaxLength(500);
        builder.Property(order => order.PickupCollectionDistrict).HasMaxLength(100);
        builder.Property(order => order.PickupCollectionInstructions).HasMaxLength(1000);
        builder.Property(order => order.CreatedAtUtc).HasPrecision(7);
        builder.Property(order => order.PreparingAtUtc).HasPrecision(7);
        builder.Property(order => order.ReadyAtUtc).HasPrecision(7);
        builder.Property(order => order.CollectedAtUtc).HasPrecision(7);
        builder.Property(order => order.BiddingAwardKey).HasDefaultValue(0L).ValueGeneratedNever();
        builder.HasAlternateKey(order => new { order.Id, order.SupplierId });
        builder.HasIndex(order => new { order.BuyerUserId, order.CheckoutKey, order.SupplierId })
            .IsUnique().HasFilter("[CheckoutKey] IS NOT NULL");
        builder.HasIndex(order => new { order.BiddingAwardId, order.SupplierId })
            .IsUnique().HasFilter("[BiddingAwardId] IS NOT NULL")
            .HasDatabaseName("UX_Orders_BiddingAward_Supplier");
        builder.HasMany(order => order.Items).WithOne().HasForeignKey(item => item.OrderId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.Navigation(order => order.Items).UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.HasMany(order => order.BiddingItems).WithOne()
            .HasForeignKey(item => new { item.OrderId, item.SupplierId, item.BiddingAwardId })
            .HasPrincipalKey(order => new { order.Id, order.SupplierId, order.BiddingAwardKey })
            .HasConstraintName("FK_BiddingOrderItems_Orders_Order_Supplier_Award")
            .OnDelete(DeleteBehavior.Restrict);
        builder.Navigation(order => order.BiddingItems).HasField("_biddingItems")
            .UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.HasOne<Ecommerce_Backend.Domain.Entities.Bidding.BiddingAward>().WithMany()
            .HasForeignKey(order => order.BiddingAwardId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(order => order.BuyerUserId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<SupplierEntity>().WithMany().HasForeignKey(order => order.SupplierId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
