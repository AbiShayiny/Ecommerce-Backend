namespace Ecommerce_Backend.Application.Services.Interfaces.Notification;

public interface INotificationWriteService
{
    // Returns true when the recipient owns the notification, including when it was already read.
    Task<bool> MarkAsReadAsync(Guid recipientUserId, long notificationId, CancellationToken cancellationToken);
}
