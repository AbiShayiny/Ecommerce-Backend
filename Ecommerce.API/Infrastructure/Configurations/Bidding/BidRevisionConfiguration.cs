using Ecommerce_Backend.Domain.Entities.Bidding;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Ecommerce_Backend.Infrastructure.Configurations.Bidding;

public sealed class BidRevisionConfiguration : IEntityTypeConfiguration<BidRevision>
{
    public void Configure(EntityTypeBuilder<BidRevision> builder)
    {
        builder.ToTable("BidRevisions", "dbo", table =>
        {
            table.HasTrigger("TR_BidRevisions_Immutable");
            table.HasCheckConstraint("CK_BidRevisions_Number", "[RevisionNumber] > 0");
            table.HasCheckConstraint("CK_BidRevisions_Snapshot", "ISJSON([Snapshot]) = 1");
        });
        builder.Property(revision => revision.Snapshot).IsRequired();
        builder.Property(revision => revision.Reason).HasMaxLength(SupplierBid.ReasonLimit);
        builder.HasIndex(revision => new { revision.SupplierBidId, revision.RevisionNumber }).IsUnique();
    }
}
