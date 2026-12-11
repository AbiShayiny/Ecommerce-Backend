using Ecommerce_Backend.Domain.Entities.Bidding;
using Ecommerce_Backend.Domain.Entities.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ProductEntity = Ecommerce_Backend.Domain.Entities.Product.Product;
using SupplierEntity = Ecommerce_Backend.Domain.Entities.Supplier.Supplier;

namespace Ecommerce_Backend.Infrastructure.Configurations.Bidding;

public sealed class BiddingAwardConfiguration : IEntityTypeConfiguration<BiddingAward>
{
    public void Configure(EntityTypeBuilder<BiddingAward> builder)
    {
        builder.ToTable("BiddingAwards", "dbo", table =>
        {
            table.HasTrigger("TR_BiddingAwards_Immutable");
            table.HasCheckConstraint("CK_BiddingAwards_Total", "[MerchandiseTotal] > 0");
        });
        builder.HasIndex(row => row.BiddingRequestId).IsUnique();
        builder.Property(row => row.MerchandiseTotal).HasPrecision(20, 2);
        builder.Property(row => row.Currency).HasMaxLength(3).IsUnicode(false).IsRequired();
        builder.HasOne<BiddingRequest>().WithMany().HasForeignKey(row => row.BiddingRequestId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(row => row.AwardedByUserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasMany(row => row.Items).WithOne().HasForeignKey(row => row.BiddingAwardId).OnDelete(DeleteBehavior.Restrict);
        builder.HasMany(row => row.Orders).WithOne().HasForeignKey(row => row.BiddingAwardId).OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class BiddingAwardItemConfiguration : IEntityTypeConfiguration<BiddingAwardItem>
{
    public void Configure(EntityTypeBuilder<BiddingAwardItem> builder)
    {
        builder.ToTable("BiddingAwardItems", "dbo", table =>
        {
            table.HasTrigger("TR_BiddingAwardItems_Immutable");
            table.HasCheckConstraint("CK_BiddingAwardItems_Amounts",
                "[Quantity] > 0 AND [UnitPrice] > 0 AND [LineTotal] = [Quantity] * [UnitPrice] AND [RevisionNumber] > 0");
        });
        builder.HasKey(row => new { row.BiddingAwardId, row.BiddingRequestItemId });
        builder.HasIndex(row => row.BiddingRequestItemId).IsUnique();
        builder.HasIndex(row => row.SupplierBidItemId).IsUnique();
        builder.Property(row => row.ProductName).HasMaxLength(200).IsRequired();
        builder.Property(row => row.UnitPrice).HasPrecision(18, 2);
        builder.Property(row => row.LineTotal).HasPrecision(18, 2);
        builder.HasOne<BiddingRequestItem>().WithMany().HasForeignKey(row => row.BiddingRequestItemId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<SupplierBid>().WithMany().HasForeignKey(row => row.SupplierBidId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<SupplierBidItem>().WithMany().HasForeignKey(row => row.SupplierBidItemId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<SupplierEntity>().WithMany().HasForeignKey(row => row.SupplierId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ProductEntity>().WithMany().HasForeignKey(row => row.ProductId).OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class BiddingOrderLinkConfiguration : IEntityTypeConfiguration<BiddingOrderLink>
{
    public void Configure(EntityTypeBuilder<BiddingOrderLink> builder)
    {
        builder.ToTable("BiddingOrderLinks", "dbo", table => table.HasTrigger("TR_BiddingOrderLinks_Immutable"));
        builder.HasKey(row => new { row.BiddingAwardId, row.SupplierId });
        builder.HasIndex(row => row.OrderId).IsUnique();
        builder.Property(row => row.SupplierBusinessName).IsRequired();
        builder.HasOne(row => row.Order).WithMany().HasForeignKey(row => row.OrderId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<SupplierEntity>().WithMany().HasForeignKey(row => row.SupplierId).OnDelete(DeleteBehavior.Restrict);
    }
}
