namespace Ecommerce_Backend.Application.DTOs.Notification;

public sealed record NotificationListResponse(
    IReadOnlyList<NotificationItemResponse> Items, long UnreadCount, string? NextCursor);

public sealed record NotificationItemResponse(
    string Id,
    string NotificationType,
    string Title,
    string Message,
    bool IsRead,
    DateTime CreatedAtUtc,
    DateTime? ReadAtUtc,
    string? RelatedEntityType,
    string? RelatedEntityId);
