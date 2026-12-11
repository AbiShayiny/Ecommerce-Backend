using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using Ecommerce_Backend.Domain.Entities.Bidding;

namespace Ecommerce_Backend.Application.DTOs.Bidding;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ExtendBiddingRequest
{
    [Required] public Guid OperationId { get; init; }
    [Range(1, ReverseBiddingSettingsVersion.MaximumAllowedMinutes)]
    public int ExtensionMinutes { get; init; }

    [Required, StringLength(ReverseBiddingSettingsVersion.ChangeReasonMaxLength)]
    public string Reason { get; init; } = string.Empty;

    [Required, MinLength(8), MaxLength(8)]
    public byte[]? RowVersion { get; init; }
}

public sealed record BiddingExtensionResponse(long BiddingRequestId, BiddingRequestStatus Status,
    int ExtensionNumber, int ExtensionMinutes, DateTimeOffset PreviousEndAtUtc, DateTimeOffset NewEndAtUtc,
    DateTimeOffset? AwardDeadlineUtc, int ExtensionsUsed, int ExtensionsRemaining, string Reason,
    DateTimeOffset ExtendedAtUtc, byte[] RowVersion);
