using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BuyerEntity = Ecommerce_Backend.Domain.Entities.Buyer.Buyer;

namespace Ecommerce_Backend.Infrastructure.Configurations.Buyer;

public sealed class BuyerConfiguration : IEntityTypeConfiguration<BuyerEntity>
{
    public void Configure(EntityTypeBuilder<BuyerEntity> builder)
    {
        builder.HasKey(buyer => buyer.Id);
        builder.Property(buyer => buyer.Id).ValueGeneratedOnAdd();

        builder.Property(buyer => buyer.FullName).IsRequired();
        builder.Property(buyer => buyer.Phone).IsRequired();
        builder.Property(buyer => buyer.Address).IsRequired();
        builder.Property(buyer => buyer.District).IsRequired();

        builder.HasIndex(buyer => buyer.ApplicationUserId).IsUnique();
        builder.HasOne(buyer => buyer.ApplicationUser)
            .WithOne()
            .HasForeignKey<BuyerEntity>(buyer => buyer.ApplicationUserId)
            .IsRequired()
            .OnDelete(DeleteBehavior.Restrict);
    }
}
