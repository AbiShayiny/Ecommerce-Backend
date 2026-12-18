using Ecommerce_Backend.Domain.Entities.Bidding;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BuyerEntity = Ecommerce_Backend.Domain.Entities.Buyer.Buyer;
namespace Ecommerce_Backend.Infrastructure.Configurations.Bidding;
public sealed class BiddingRequestMutationOutcomeConfiguration : IEntityTypeConfiguration<BiddingRequestMutationOutcome>
{
    public void Configure(EntityTypeBuilder<BiddingRequestMutationOutcome> b)
    {
        b.ToTable("BiddingRequestMutationOutcomes","dbo"); b.HasKey(x=>x.Id);
        b.Property(x=>x.OperationType).HasMaxLength(32).IsUnicode(false).IsRequired();
        b.Property(x=>x.ResourceScope).HasMaxLength(64).IsUnicode(false).IsRequired();
        b.Property(x=>x.RequestFingerprint).HasMaxLength(64).IsUnicode(false).IsRequired();
        b.Property(x=>x.ResultPayload).IsRequired();
        b.HasIndex(x=>new{x.BuyerId,x.OperationType,x.IdempotencyKey}).IsUnique()
            .HasDatabaseName("UX_BiddingRequestMutationOutcomes_Buyer_Operation_Key");
        b.HasOne<BuyerEntity>().WithMany().HasForeignKey(x=>x.BuyerId).OnDelete(DeleteBehavior.Restrict);
    }
}
