using Ecommerce_Backend.Domain.Entities.Bidding;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SupplierEntity = Ecommerce_Backend.Domain.Entities.Supplier.Supplier;

namespace Ecommerce_Backend.Infrastructure.Configurations.Bidding;

public sealed class BiddingOfferConfiguration : IEntityTypeConfiguration<BiddingOffer>
{
    public void Configure(EntityTypeBuilder<BiddingOffer> builder)
    {
        builder.ToTable("BiddingOffers", "dbo", table =>
        {
            table.HasCheckConstraint("CK_BiddingOffers_TotalAmount", "[TotalAmount] > 0");
            table.HasCheckConstraint("CK_BiddingOffers_Currency", "LEN([Currency]) = 3");
            table.HasCheckConstraint("CK_BiddingOffers_Status", "[Status] IN (1, 2)");
            table.HasCheckConstraint("CK_BiddingOffers_Timestamps", "[UpdatedAtUtc] >= [CreatedAtUtc]");
        });
        builder.HasKey(offer => offer.Id);
        builder.Property(offer => offer.Id).UseIdentityColumn();
        builder.Property(offer => offer.Status).HasConversion<int>().IsRequired();
        builder.Property(offer => offer.TotalAmount).HasPrecision(18, 2).IsRequired();
        builder.Property(offer => offer.Currency).HasMaxLength(3).IsUnicode(false).IsRequired();
        builder.Property(offer => offer.CreatedAtUtc).HasPrecision(7).IsRequired();
        builder.Property(offer => offer.UpdatedAtUtc).HasPrecision(7).IsRequired();
        builder.Property(offer => offer.RowVersion).IsRowVersion().IsRequired();
        builder.HasAlternateKey(offer => new { offer.Id, offer.BiddingRequestId });
        builder.HasAlternateKey(offer => new { offer.Id, offer.BiddingRequestId, offer.SupplierId });
        builder.HasIndex(offer => new { offer.BiddingRequestId, offer.SupplierId })
            .IsUnique().HasDatabaseName("UX_BiddingOffers_BiddingRequestId_SupplierId");
        builder.HasOne<BiddingRequest>().WithMany().HasForeignKey(offer => offer.BiddingRequestId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<SupplierEntity>().WithMany().HasForeignKey(offer => offer.SupplierId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasMany(offer => offer.Items).WithOne()
            .HasForeignKey(item => new { item.BiddingOfferId, item.BiddingRequestId })
            .HasPrincipalKey(offer => new { offer.Id, offer.BiddingRequestId })
            .OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(offer => offer.Items).HasField("_items")
            .UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}
