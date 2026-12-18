namespace Ecommerce_Backend.Application.DTOs.Order;

public sealed record BiddingOrderItemResponse(
    long BiddingAwardItemId, long BiddingOfferId, long BiddingRequestItemId, int Quantity,
    decimal UnitPrice, decimal LineTotal);
