using Ecommerce_Backend.Application.DTOs.Notification;

namespace Ecommerce_Backend.Application.Services.Interfaces.Notification;

public interface INotificationQueryService
{
    // A null result indicates an invalid continuation cursor.
    Task<NotificationListResponse?> ListAsync(
        Guid recipientUserId, NotificationListQuery query, CancellationToken cancellationToken);
}
