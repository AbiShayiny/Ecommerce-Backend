using Ecommerce_Backend.Domain.Entities.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using OrderEntity = Ecommerce_Backend.Domain.Entities.Order.Order;
using PaymentEntity = Ecommerce_Backend.Domain.Entities.Payment.Payment;

namespace Ecommerce_Backend.Infrastructure.Configurations.Payment;

public sealed class PaymentConfiguration : IEntityTypeConfiguration<PaymentEntity>
{
    public void Configure(EntityTypeBuilder<PaymentEntity> builder)
    {
        builder.ToTable("Payments", "dbo");
        builder.HasKey(payment => payment.OrderId);
        builder.Property(payment => payment.OrderId).ValueGeneratedNever();
        builder.Property(payment => payment.AmountDue).HasPrecision(18, 2);
        builder.HasOne<OrderEntity>().WithOne(order => order.Payment)
            .HasForeignKey<PaymentEntity>(payment => payment.OrderId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(payment => payment.ConfirmedBySupplierUserId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
