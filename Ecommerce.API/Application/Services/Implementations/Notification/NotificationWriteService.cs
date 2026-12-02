using Ecommerce_Backend.Application.Services.Interfaces.Notification;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Ecommerce_Backend.Application.Services.Implementations.Notification;

public sealed class NotificationWriteService(ApplicationDbContext dbContext) : INotificationWriteService
{
    public async Task<bool> MarkAsReadAsync(
        Guid recipientUserId, long notificationId, CancellationToken cancellationToken)
    {
        var owned = dbContext.Notifications.Where(notification =>
            notification.Id == notificationId && notification.RecipientUserId == recipientUserId);
        var now = DateTimeOffset.UtcNow;

        // SQL Server evaluates the unread predicate and writes both fields in the same statement.
        var updated = await owned.Where(notification => !notification.IsRead)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(notification => notification.IsRead, true)
                .SetProperty(notification => notification.ReadAtUtc, notification =>
                    now >= notification.CreatedAtUtc
                        ? now
                        : EF.Functions.AtTimeZone(notification.CreatedAtUtc, "UTC")),
                cancellationToken);

        return updated != 0 || await owned.AnyAsync(cancellationToken);
    }
}
