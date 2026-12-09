using Ecommerce_Backend.Domain.Entities.Order;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ProductEntity = Ecommerce_Backend.Domain.Entities.Product.Product;

namespace Ecommerce_Backend.Infrastructure.Configurations.Order;

public sealed class OrderItemConfiguration : IEntityTypeConfiguration<OrderItem>
{
    public void Configure(EntityTypeBuilder<OrderItem> builder)
    {
        builder.ToTable("OrderItems", "dbo", table =>
        {
            table.HasCheckConstraint("CK_OrderItems_PositiveQuantity", "[Quantity] > 0");
            table.HasCheckConstraint("CK_OrderItems_LineNumber", "[LineNumber] >= 0");
        });
        builder.HasKey(item => new { item.OrderId, item.ProductId, item.LineNumber });
        builder.Property(item => item.LineNumber).HasDefaultValue(0).ValueGeneratedNever();
        builder.Property(item => item.ProductName).HasMaxLength(200).IsRequired();
        builder.Property(item => item.UnitPrice).HasPrecision(18, 2);
        builder.Property(item => item.LineTotal).HasPrecision(18, 2);
        builder.HasOne<ProductEntity>().WithMany().HasForeignKey(item => item.ProductId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
