using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using Ecommerce_Backend.Domain.Entities.Bidding;

namespace Ecommerce_Backend.Application.DTOs.Bidding;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record CreateBiddingAwardRequest
{
    [Required, MinLength(8), MaxLength(8)]
    public byte[] RequestRowVersion { get; init; } = [];
    [Required, MinLength(1), MaxLength(BiddingRequest.ItemLimit)]
    public IReadOnlyList<BiddingAwardSelection> Items { get; init; } = [];
}

public sealed record BiddingAwardSelection
{
    [Range(1, long.MaxValue)] public long BiddingRequestItemId { get; init; }
    [Range(1, long.MaxValue)] public long OfferId { get; init; }
}

public sealed record BiddingAwardItemResponse(
    long BiddingRequestItemId, long OfferId, int Quantity, decimal UnitPrice, decimal LineTotal);

public sealed record BiddingAwardResponse(
    long Id, long BiddingRequestId, BiddingAwardStatus Status, DateTimeOffset AwardedAtUtc,
    string Currency, decimal TotalAmount, IReadOnlyList<BiddingAwardItemResponse> Items,
    byte[] AwardRowVersion);

[JsonConverter(typeof(JsonStringEnumConverter<BiddingAwardStatus>))]
public enum BiddingAwardStatus { Finalized = 1 }
public enum BiddingAwardOutcome { Success, BuyerIneligible, NotFound, Invalid, Conflict }
public sealed record BiddingAwardResult(BiddingAwardOutcome Outcome,
    BiddingAwardResponse? Award = null, string? Error = null);

public sealed record BiddingAwardReadResult(BiddingAwardOutcome Outcome,
    BiddingAwardResponse? Award = null);

public sealed record BiddingAwardOperationStatus(string State, string OperationType,
    long? RequestId, long? AwardId, int? HttpStatusCode, BiddingAwardResponse? Result);
