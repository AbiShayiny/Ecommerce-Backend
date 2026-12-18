using Ecommerce_Backend.Domain.Entities.Bidding;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Ecommerce_Backend.Infrastructure.Configurations.Bidding;

public sealed class BiddingRequestExtensionConfiguration : IEntityTypeConfiguration<BiddingRequestExtension>
{
    public void Configure(EntityTypeBuilder<BiddingRequestExtension> builder)
    {
        builder.ToTable("BiddingRequestExtensions", "dbo", table =>
        {
            table.HasCheckConstraint("CK_BiddingRequestExtensions_Number", "[ExtensionNumber] > 0");
            table.HasCheckConstraint("CK_BiddingRequestExtensions_Minutes", "[ExtensionMinutes] > 0");
            table.HasCheckConstraint("CK_BiddingRequestExtensions_Deadline", "[NewEndAtUtc] > [PreviousEndAtUtc]");
            table.HasCheckConstraint("CK_BiddingRequestExtensions_Duration",
                "DATEDIFF_BIG(SECOND, [PreviousEndAtUtc], [NewEndAtUtc]) = CONVERT(bigint, [ExtensionMinutes]) * 60");
        });
        builder.HasKey(extension => extension.Id);
        builder.Property(extension => extension.Id).UseIdentityColumn();
        builder.Property(extension => extension.PreviousEndAtUtc).HasPrecision(7).IsRequired();
        builder.Property(extension => extension.NewEndAtUtc).HasPrecision(7).IsRequired();
        builder.Property(extension => extension.CreatedAtUtc).HasPrecision(7).IsRequired();
        builder.HasIndex(extension => new { extension.BiddingRequestId, extension.ExtensionNumber })
            .IsUnique().HasDatabaseName("UX_BiddingRequestExtensions_Request_Number");
        builder.HasOne<BiddingRequest>().WithMany().HasForeignKey(extension => extension.BiddingRequestId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
