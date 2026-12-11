using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using Ecommerce_Backend.Application.DTOs.Notification;
using Ecommerce_Backend.Application.Services.Interfaces.Notification;
using Ecommerce_Backend.Domain.Entities.Notification;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;

namespace Ecommerce_Backend.Application.Services.Implementations.Notification;

public sealed class NotificationQueryService(
    ApplicationDbContext dbContext, IDataProtectionProvider dataProtectionProvider) : INotificationQueryService
{
    public async Task<NotificationListResponse?> ListAsync(
        Guid recipientUserId, NotificationListQuery query, CancellationToken cancellationToken)
    {
        var protector = dataProtectionProvider.CreateProtector(
            "Bidlify.Notifications.Cursor.v1", recipientUserId.ToString("D"), query.Read);
        if (query.BiddingOnly)
            protector = protector.CreateProtector("bidding");
        if (!TryReadCursor(protector, query.Cursor, out var cursor))
        {
            return null;
        }

        var inbox = dbContext.Notifications.AsNoTracking()
            .Where(notification => notification.RecipientUserId == recipientUserId);
        if (query.BiddingOnly)
            inbox = inbox.Where(notification => notification.NotificationType == NotificationType.BiddingUpdate ||
                notification.EventKey.StartsWith("bidding-order:"));
        var page = query.Read switch
        {
            "read" => inbox.Where(notification => notification.IsRead),
            "unread" => inbox.Where(notification => !notification.IsRead),
            _ => inbox
        };

        if (cursor is { } boundary)
        {
            page = page.Where(notification => notification.CreatedAtUtc < boundary.CreatedAtUtc ||
                (notification.CreatedAtUtc == boundary.CreatedAtUtc && notification.Id < boundary.Id));
        }

        var rows = await page.OrderByDescending(notification => notification.CreatedAtUtc)
            .ThenByDescending(notification => notification.Id)
            .Take(query.PageSize + 1)
            .Select(notification => new
            {
                notification.Id, notification.NotificationType, notification.Title, notification.Message,
                notification.IsRead, notification.CreatedAtUtc, notification.ReadAtUtc,
                notification.RelatedEntityType, notification.RelatedEntityId
            })
            .ToListAsync(cancellationToken);

        var items = rows.Take(query.PageSize).Select(row => new NotificationItemResponse(
            row.Id.ToString(CultureInfo.InvariantCulture), row.NotificationType.ToString(),
            row.Title, row.Message, row.IsRead, row.CreatedAtUtc.UtcDateTime, row.ReadAtUtc?.UtcDateTime,
            row.RelatedEntityType?.ToString(), row.RelatedEntityId)).ToArray();

        string? nextCursor = null;
        if (rows.Count > query.PageSize)
        {
            var last = rows[query.PageSize - 1];
            var payload = new byte[16];
            BinaryPrimitives.WriteInt64BigEndian(payload, last.CreatedAtUtc.UtcTicks);
            BinaryPrimitives.WriteInt64BigEndian(payload.AsSpan(8), last.Id);
            nextCursor = WebEncoders.Base64UrlEncode(protector.Protect(payload));
        }

        // The page and count may see different committed instants.
        var unreadCount = await inbox.LongCountAsync(notification => !notification.IsRead, cancellationToken);
        return new NotificationListResponse(items, unreadCount, nextCursor);
    }

    private static bool TryReadCursor(
        IDataProtector protector, string? token, out (DateTimeOffset CreatedAtUtc, long Id)? cursor)
    {
        cursor = null;
        if (token is null)
        {
            return true;
        }

        try
        {
            var encoded = WebEncoders.Base64UrlDecode(token);
            if (WebEncoders.Base64UrlEncode(encoded) != token)
            {
                return false;
            }

            var payload = protector.Unprotect(encoded);
            if (payload.Length != 16)
            {
                return false;
            }

            var ticks = BinaryPrimitives.ReadInt64BigEndian(payload);
            var id = BinaryPrimitives.ReadInt64BigEndian(payload.AsSpan(8));
            if (ticks < 0 || ticks > DateTimeOffset.MaxValue.Ticks || id <= 0)
            {
                return false;
            }

            cursor = (new DateTimeOffset(ticks, TimeSpan.Zero), id);
            return true;
        }
        catch (Exception exception) when (exception is FormatException or CryptographicException)
        {
            return false;
        }
    }
}
