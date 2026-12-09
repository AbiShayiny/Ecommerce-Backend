using System.Globalization;
using Ecommerce_Backend.Domain.Entities.Bidding;
using Ecommerce_Backend.Domain.Entities.Notification;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Ecommerce_Backend.Application.Services.Implementations.Bidding;

public sealed class BiddingNotificationWriter(ApplicationDbContext db)
{
    // Inbox writes share the request transaction. The existing unique event key also guards retries.
    public Task<int> RequestEventAsync(long requestId, string eventName, string title, string message,
        DateTimeOffset at, CancellationToken ct, bool notifyParticipants = false)
    {
        var related = requestId.ToString(CultureInfo.InvariantCulture);
        var key = $"bidding:{related}:{eventName}";
        return db.Database.ExecuteSqlInterpolatedAsync($"""
            WITH recipients AS (
                SELECT buyer.ApplicationUserId
                FROM dbo.BiddingRequests request JOIN dbo.Buyers buyer ON buyer.Id = request.BuyerId
                WHERE request.Id = {requestId}
                UNION
                SELECT supplier.ApplicationUserId
                FROM dbo.SupplierBids bid JOIN dbo.Suppliers supplier ON supplier.Id = bid.SupplierId
                WHERE {notifyParticipants} = 1 AND bid.BiddingRequestId = {requestId} AND bid.Status = {(int)SupplierBidStatus.Active}
            )
            INSERT INTO dbo.Notifications
                (RecipientUserId, NotificationType, Title, Message, IsRead, CreatedAtUtc, RelatedEntityType, RelatedEntityId, EventKey)
            SELECT recipient.ApplicationUserId, {(short)NotificationType.BiddingUpdate}, {title}, {message}, 0,
                {at}, {(short)RelatedEntityType.BiddingRequest}, {related}, {key}
            FROM recipients recipient JOIN dbo.AspNetUsers account ON account.Id = recipient.ApplicationUserId AND account.IsActive = 1
            WHERE NOT EXISTS (SELECT 1 FROM dbo.Notifications n WITH (UPDLOCK, HOLDLOCK)
                WHERE n.RecipientUserId = recipient.ApplicationUserId AND n.NotificationType = {(short)NotificationType.BiddingUpdate}
                    AND n.EventKey = {key})
            """, ct);
    }

    public async Task AwardEventsAsync(BiddingAward award, CancellationToken ct)
    {
        var related = award.BiddingRequestId.ToString(CultureInfo.InvariantCulture);
        var outcomeKey = $"bidding:{related}:outcome";
        await RequestEventAsync(award.BiddingRequestId, "awarded", "Bidding award confirmed",
            "Your selection was confirmed and the related orders are available.", award.AwardedAtUtc, ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO dbo.Notifications
                (RecipientUserId, NotificationType, Title, Message, IsRead, CreatedAtUtc, RelatedEntityType, RelatedEntityId, EventKey)
            SELECT supplier.ApplicationUserId, {(short)NotificationType.BiddingUpdate}, N'Bidding outcome available',
                CASE WHEN link.OrderId IS NOT NULL THEN N'One or more of your offers were selected.'
                     ELSE N'Your quotation was not selected.' END, 0, {award.AwardedAtUtc},
                {(short)RelatedEntityType.BiddingRequest}, {related}, {outcomeKey}
            FROM dbo.SupplierBids bid
            JOIN dbo.Suppliers supplier ON supplier.Id = bid.SupplierId
            JOIN dbo.AspNetUsers account ON account.Id = supplier.ApplicationUserId AND account.IsActive = 1
            LEFT JOIN dbo.BiddingOrderLinks link ON link.BiddingAwardId = {award.Id} AND link.SupplierId = supplier.Id
            WHERE bid.BiddingRequestId = {award.BiddingRequestId} AND bid.Status = {(int)SupplierBidStatus.Active}
                AND NOT EXISTS (SELECT 1 FROM dbo.Notifications n WITH (UPDLOCK, HOLDLOCK)
                    WHERE n.RecipientUserId = supplier.ApplicationUserId AND n.NotificationType = {(short)NotificationType.BiddingUpdate}
                        AND n.EventKey = {outcomeKey})
            """, ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            WITH deliveries AS (
                SELECT orderRow.BuyerUserId AS Recipient, CONVERT(varchar(36), link.OrderId) AS OrderRef,
                    {(short)NotificationType.OrderPlaced} AS EventType, N'Bidding order placed' AS Title
                FROM dbo.BiddingOrderLinks link JOIN dbo.Orders orderRow ON orderRow.Id = link.OrderId
                WHERE link.BiddingAwardId = {award.Id}
                UNION ALL
                SELECT supplier.ApplicationUserId, CONVERT(varchar(36), link.OrderId),
                    {(short)NotificationType.NewOrderReceived}, N'New bidding order received'
                FROM dbo.BiddingOrderLinks link JOIN dbo.Suppliers supplier ON supplier.Id = link.SupplierId
                WHERE link.BiddingAwardId = {award.Id}
            )
            INSERT INTO dbo.Notifications
                (RecipientUserId, NotificationType, Title, Message, IsRead, CreatedAtUtc, RelatedEntityType, RelatedEntityId, EventKey)
            SELECT delivery.Recipient, delivery.EventType, delivery.Title, N'An order was generated from the award.',
                0, {award.AwardedAtUtc}, {(short)RelatedEntityType.Order}, delivery.OrderRef, 'bidding-order:' + delivery.OrderRef
            FROM deliveries delivery JOIN dbo.AspNetUsers account ON account.Id = delivery.Recipient AND account.IsActive = 1
            WHERE NOT EXISTS (SELECT 1 FROM dbo.Notifications n WITH (UPDLOCK, HOLDLOCK)
                WHERE n.RecipientUserId = delivery.Recipient AND n.NotificationType = delivery.EventType
                    AND n.EventKey = 'bidding-order:' + delivery.OrderRef)
            """, ct);
    }
}
