using Ecommerce_Backend.Domain.Entities.Bidding;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BuyerEntity = Ecommerce_Backend.Domain.Entities.Buyer.Buyer;

namespace Ecommerce_Backend.Infrastructure.Configurations.Bidding;

public sealed class BiddingRequestConfiguration : IEntityTypeConfiguration<BiddingRequest>
{
    public void Configure(EntityTypeBuilder<BiddingRequest> builder)
    {
        builder.ToTable("BiddingRequests", "dbo", table =>
        {
            table.HasCheckConstraint("CK_BiddingRequests_Budget", "[TargetBudget] IS NULL OR [TargetBudget] > 0");
            table.HasCheckConstraint("CK_BiddingRequests_Duration",
                $"[DurationMinutes] IS NULL OR [DurationMinutes] BETWEEN 1 AND {ReverseBiddingSettingsVersion.MaximumAllowedMinutes}");
            table.HasCheckConstraint("CK_BiddingRequests_Extensions",
                "[ExtensionCount] >= 0 AND [TotalExtensionMinutes] >= 0 AND [ExtensionCount] <= [TotalExtensionMinutes]");
            table.HasCheckConstraint("CK_BiddingRequests_Publication", """
                ([Status] = 0 AND [SettingsVersionId] IS NULL AND [StartAtUtc] IS NULL
                    AND [EndAtUtc] IS NULL AND [PublishedAtUtc] IS NULL)
                OR ([Status] BETWEEN 1 AND 6 AND [SettingsVersionId] IS NOT NULL
                    AND [DurationMinutes] IS NOT NULL AND [StartAtUtc] IS NOT NULL
                    AND [EndAtUtc] IS NOT NULL AND [PublishedAtUtc] IS NOT NULL
                    AND [StartAtUtc] >= [PublishedAtUtc] AND [EndAtUtc] > [StartAtUtc])
                """);
            table.HasCheckConstraint("CK_BiddingRequests_Cancellation", """
                ([Status] = 4 AND [CancelledAtUtc] IS NOT NULL AND [CancelledAtUtc] >= [PublishedAtUtc]
                    AND [CancellationReason] IS NOT NULL AND LEN(LTRIM(RTRIM([CancellationReason]))) > 0)
                OR ([Status] <> 4 AND [CancelledAtUtc] IS NULL AND [CancellationReason] IS NULL)
                """);
        });

        builder.Property(request => request.Title).HasMaxLength(BiddingRequest.TitleLimit).IsRequired();
        builder.Property(request => request.DeliveryLocation).HasMaxLength(BiddingRequest.DeliveryLocationLimit).IsRequired();
        builder.Property(request => request.TargetBudget).HasPrecision(18, 2);
        builder.Property(request => request.CancellationReason).HasMaxLength(ReverseBiddingSettingsVersion.ChangeReasonMaxLength);
        builder.Property(request => request.ExtensionCount).HasDefaultValue(0).IsRequired();
        builder.Property(request => request.TotalExtensionMinutes).HasDefaultValue(0).IsRequired();
        builder.Property(request => request.RowVersion).IsRowVersion().IsRequired();
        builder.HasOne<BuyerEntity>().WithMany().HasForeignKey(request => request.BuyerId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ReverseBiddingSettingsVersion>().WithMany().HasForeignKey(request => request.SettingsVersionId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasMany(request => request.Items).WithOne().HasForeignKey(item => item.BiddingRequestId)
            .OnDelete(DeleteBehavior.ClientCascade);
        builder.HasIndex(request => new { request.BuyerId, request.CreatedAtUtc, request.Id }).IsDescending(false, true, true);
    }
}
