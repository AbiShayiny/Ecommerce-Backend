using Ecommerce_Backend.Domain.Entities.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NotificationEntity = Ecommerce_Backend.Domain.Entities.Notification.Notification;

namespace Ecommerce_Backend.Infrastructure.Configurations.Notification;

public sealed class NotificationConfiguration : IEntityTypeConfiguration<NotificationEntity>
{
    public void Configure(EntityTypeBuilder<NotificationEntity> builder)
    {
        builder.ToTable("Notifications", "dbo", table =>
        {
            table.HasCheckConstraint("CK_Notifications_NotificationType", "[NotificationType] BETWEEN 1 AND 9");
            table.HasCheckConstraint("CK_Notifications_ReadState",
                "([IsRead] = 0 AND [ReadAtUtc] IS NULL) OR ([IsRead] = 1 AND [ReadAtUtc] IS NOT NULL AND [ReadAtUtc] >= [CreatedAtUtc])");
            table.HasCheckConstraint("CK_Notifications_RelatedEntity",
                "([RelatedEntityType] IS NULL AND [RelatedEntityId] IS NULL) OR ([RelatedEntityType] IS NOT NULL AND [RelatedEntityType] BETWEEN 1 AND 4 AND [RelatedEntityId] IS NOT NULL)");
        });

        builder.HasKey(notification => notification.Id);
        builder.Property(notification => notification.Id).UseIdentityColumn();
        builder.Property(notification => notification.NotificationType).HasConversion<short>();
        builder.Property(notification => notification.Title).HasMaxLength(160).IsRequired();
        builder.Property(notification => notification.Message).HasMaxLength(1000).IsRequired();
        builder.Property(notification => notification.IsRead).HasDefaultValue(false);
        builder.Property(notification => notification.CreatedAtUtc).HasPrecision(7);
        builder.Property(notification => notification.ReadAtUtc).HasPrecision(7);
        builder.Property(notification => notification.RelatedEntityType).HasConversion<short>();
        builder.Property(notification => notification.RelatedEntityId).IsUnicode(false).HasMaxLength(36);
        builder.Property(notification => notification.EventKey).IsUnicode(false).HasMaxLength(128).IsRequired();

        builder.HasOne<ApplicationUser>().WithMany()
            .HasForeignKey(notification => notification.RecipientUserId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(notification => new { notification.RecipientUserId, notification.NotificationType, notification.EventKey })
            .IsUnique();
        builder.HasIndex(notification => new { notification.RecipientUserId, notification.CreatedAtUtc, notification.Id },
                "IX_Notifications_Inbox")
            .IsDescending(false, true, true);
        builder.HasIndex(notification => new { notification.RecipientUserId, notification.CreatedAtUtc, notification.Id },
                "IX_Notifications_Unread")
            .IsDescending(false, true, true)
            .HasFilter("[IsRead] = 0");
    }
}
