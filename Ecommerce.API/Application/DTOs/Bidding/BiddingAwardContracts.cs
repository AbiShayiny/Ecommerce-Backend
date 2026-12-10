using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using Ecommerce_Backend.Application.DTOs.Order;
using Ecommerce_Backend.Domain.Entities.Bidding;
using Ecommerce_Backend.Domain.Enums.Payment;

namespace Ecommerce_Backend.Application.DTOs.Bidding;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ConfirmBiddingAward
{
    [Required]
    public Guid OperationId { get; init; }

    [Required, MinLength(8), MaxLength(8)]
    public byte[]? RequestRowVersion { get; init; }

    [Required, EnumDataType(typeof(PaymentMethod))]
    public PaymentMethod? PaymentMethod { get; init; }

    [Required, MinLength(1), MaxLength(BiddingRequest.ItemLimit)]
    public BiddingAwardSelection[] Allocations { get; init; } = [];
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record BiddingAwardSelection
{
    [Range(1, long.MaxValue)]
    public long BiddingRequestItemId { get; init; }
    [Range(1, long.MaxValue)]
    public long SupplierBidId { get; init; }
    [Range(1, long.MaxValue)]
    public long SupplierBidItemId { get; init; }
    [Range(1, int.MaxValue)]
    public int LatestRevisionNumber { get; init; }
    [Required, MinLength(8), MaxLength(8)]
    public byte[]? QuotationRowVersion { get; init; }
}

public sealed record BiddingAwardLine(long BiddingRequestItemId, long SupplierBidId, long SupplierBidItemId,
    int RevisionNumber, int ProductId, string ProductName, int Quantity, decimal UnitPrice, decimal LineTotal);

public sealed record BiddingAwardSupplier(int SupplierId, string SupplierBusinessName, Guid OrderId,
    decimal MerchandiseTotal, IReadOnlyList<BiddingAwardLine> Items);

public sealed record BiddingAwardResponse(Guid AwardId, long BiddingRequestId, DateTimeOffset AwardedAtUtc,
    string Currency, decimal MerchandiseTotal, IReadOnlyList<BiddingAwardSupplier> Suppliers);

public sealed record BiddingGeneratedOrders(Guid AwardId, long BiddingRequestId, IReadOnlyList<OrderDetailsResponse> Orders);
