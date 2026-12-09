namespace Ecommerce_Backend.Application.DTOs.Bidding;

public sealed record UpdateBiddingSettingsRequest
{
    public required long ExpectedCurrentVersionId { get; init; }
    public required string ChangeReason { get; init; }
    public required BiddingSettingsResponse Settings { get; init; }
}
