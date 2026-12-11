using Ecommerce_Backend.Domain.Entities.Bidding;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Ecommerce_Backend.Infrastructure.Configurations.Bidding;

public sealed class BiddingLifecycleWorkConfiguration : IEntityTypeConfiguration<BiddingLifecycleWork>
{
    public void Configure(EntityTypeBuilder<BiddingLifecycleWork> builder)
    {
        builder.ToTable("BiddingLifecycleWork", "dbo");
        builder.HasKey(work => work.BiddingRequestId);
        builder.HasIndex(work => new { work.NextAtUtc, work.BiddingRequestId }).HasFilter("[NextAtUtc] IS NOT NULL");
        builder.HasOne<BiddingRequest>().WithMany().HasForeignKey(work => work.BiddingRequestId).OnDelete(DeleteBehavior.Restrict);
    }
}
