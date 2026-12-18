using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using Ecommerce_Backend.Domain.Enums.Order;
using Ecommerce_Backend.Domain.Enums.Payment;

namespace Ecommerce_Backend.Application.DTOs.Bidding;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ConvertBiddingAwardToOrdersRequest
{
    [EnumDataType(typeof(PaymentMethod))]
    public PaymentMethod PaymentMethod { get; init; }
}

[JsonConverter(typeof(JsonStringEnumConverter<BiddingOrderConversionStatus>))]
public enum BiddingOrderConversionStatus { Converted = 1 }
public enum BiddingOrderConversionOutcome { Success, BuyerIneligible, NotFound, Invalid, Conflict }

public sealed record BiddingOrderLineResponse(
    long BiddingAwardItemId, long BiddingOfferId, long BiddingRequestItemId, int Quantity,
    decimal UnitPrice, decimal LineTotal);

public sealed record BiddingConvertedOrderResponse(
    Guid OrderId, OrderPaymentState OrderStatus,
    PaymentStatus PaymentStatus, string Currency, decimal Total,
    IReadOnlyList<BiddingOrderLineResponse> Items);

public sealed record BiddingOrderConversionResponse(
    long BiddingRequestId, long AwardId, BiddingOrderConversionStatus Status,
    string Currency, decimal Total, DateTimeOffset ConvertedAtUtc,
    IReadOnlyList<BiddingConvertedOrderResponse> Orders);

public sealed record BiddingOrderConversionResult(
    BiddingOrderConversionOutcome Outcome, BiddingOrderConversionResponse? Response = null,
    string? Error = null);

public sealed record BiddingConversionOperationStatus(string State, BiddingOrderConversionResponse? Result = null);
