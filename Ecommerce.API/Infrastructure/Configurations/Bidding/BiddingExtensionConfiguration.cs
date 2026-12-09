using Ecommerce_Backend.Domain.Entities.Bidding;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BuyerEntity = Ecommerce_Backend.Domain.Entities.Buyer.Buyer;

namespace Ecommerce_Backend.Infrastructure.Configurations.Bidding;

public sealed class BiddingExtensionConfiguration : IEntityTypeConfiguration<BiddingExtension>
{
    public void Configure(EntityTypeBuilder<BiddingExtension> builder)
    {
        builder.ToTable("BiddingExtensions", "dbo", table =>
        {
            table.HasTrigger("TR_BiddingExtensions_Immutable");
            table.HasCheckConstraint("CK_BiddingExtensions_Number", "[ExtensionNumber] > 0");
            table.HasCheckConstraint("CK_BiddingExtensions_Duration", $"""
                [ExtensionMinutes] BETWEEN 1 AND {ReverseBiddingSettingsVersion.MaximumAllowedMinutes}
                AND [NewEndAtUtc] > [PreviousEndAtUtc]
                AND [NewEndAtUtc] = DATEADD(minute, [ExtensionMinutes], [PreviousEndAtUtc])
                AND [CreatedAtUtc] < [PreviousEndAtUtc]
                """);
            table.HasCheckConstraint("CK_BiddingExtensions_Reason", "LEN(LTRIM(RTRIM([Reason]))) > 0");
        });

        builder.Property(extension => extension.Reason).IsRequired()
            .HasMaxLength(ReverseBiddingSettingsVersion.ChangeReasonMaxLength);
        builder.HasOne<BiddingRequest>().WithMany().HasForeignKey(extension => extension.BiddingRequestId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<BuyerEntity>().WithMany().HasForeignKey(extension => extension.ExtendedByBuyerId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(extension => new { extension.BiddingRequestId, extension.ExtensionNumber }).IsUnique();
    }
}
