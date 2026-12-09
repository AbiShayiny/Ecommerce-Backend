using Ecommerce_Backend.Domain.Entities.Bidding;
using Ecommerce_Backend.Domain.Entities.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Ecommerce_Backend.Infrastructure.Configurations.Bidding;

public sealed class ReverseBiddingSettingsVersionConfiguration : IEntityTypeConfiguration<ReverseBiddingSettingsVersion>
{
    internal const string SuccessorIndex = "UX_ReverseBiddingSettingsVersions_PreviousVersionId";

    public void Configure(EntityTypeBuilder<ReverseBiddingSettingsVersion> builder)
    {
        builder.ToTable("ReverseBiddingSettingsVersions", "dbo", table =>
        {
            table.HasCheckConstraint("CK_ReverseBiddingSettingsVersions_Durations", $"""
                [MinimumDurationMinutes] > 0 AND [MinimumDurationMinutes] <= [DefaultDurationMinutes]
                AND [DefaultDurationMinutes] <= [MaximumDurationMinutes]
                AND [MaximumDurationMinutes] <= {ReverseBiddingSettingsVersion.MaximumAllowedMinutes}
                AND [AwardWindowMinutes] BETWEEN 1 AND {ReverseBiddingSettingsVersion.MaximumAllowedMinutes}
                """);
            table.HasCheckConstraint("CK_ReverseBiddingSettingsVersions_Extensions", $"""
                [MaximumExtensions] BETWEEN 0 AND {ReverseBiddingSettingsVersion.MaximumAllowedExtensions}
                AND [MaximumExtensionMinutes] BETWEEN 0 AND [MaximumDurationMinutes]
                AND ([AllowExtensions] = 0 OR ([MaximumExtensions] > 0 AND [MaximumExtensionMinutes] > 0))
                """);
            table.HasCheckConstraint("CK_ReverseBiddingSettingsVersions_Reminders", $"""
                [ReminderBeforeMinutes] BETWEEN 0 AND {ReverseBiddingSettingsVersion.MaximumAllowedMinutes}
                AND ([EnableDeadlineReminders] = 0 OR
                    ([ReminderBeforeMinutes] > 0 AND [ReminderBeforeMinutes] < [MinimumDurationMinutes]))
                """);
            table.HasCheckConstraint("CK_ReverseBiddingSettingsVersions_History", """
                ([Id] = 1 AND [PreviousVersionId] IS NULL AND [ChangedByAdminUserId] IS NULL)
                OR ([PreviousVersionId] IS NOT NULL AND [PreviousVersionId] < [Id]
                    AND [ChangedByAdminUserId] IS NOT NULL)
                """);
            table.HasCheckConstraint("CK_ReverseBiddingSettingsVersions_ChangeReason",
                "LEN(LTRIM(RTRIM([ChangeReason]))) > 0");
        });

        builder.HasKey(version => version.Id);
        builder.Property(version => version.Id).UseIdentityColumn();
        builder.Property(version => version.EffectiveAtUtc).HasPrecision(7);
        builder.Property(version => version.ChangeReason).IsRequired()
            .HasMaxLength(ReverseBiddingSettingsVersion.ChangeReasonMaxLength);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(version => version.ChangedByAdminUserId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ReverseBiddingSettingsVersion>().WithMany().HasForeignKey(version => version.PreviousVersionId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(version => version.PreviousVersionId, SuccessorIndex)
            .IsUnique().HasFilter("[PreviousVersionId] IS NOT NULL");

        builder.HasData(new
        {
            Id = 1L,
            MinimumDurationMinutes = 60,
            MaximumDurationMinutes = 10_080,
            DefaultDurationMinutes = 1_440,
            AwardWindowMinutes = 2_880,
            AllowScheduledBidding = true,
            AllowExtensions = true,
            MaximumExtensions = 1,
            MaximumExtensionMinutes = 1_440,
            EnableDeadlineReminders = true,
            ReminderBeforeMinutes = 30,
            EffectiveAtUtc = new DateTimeOffset(2026, 12, 7, 0, 0, 0, TimeSpan.Zero),
            ChangeReason = "Initial system configuration"
        });
    }
}
