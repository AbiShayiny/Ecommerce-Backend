using System.Text.Json.Serialization;

namespace Ecommerce_Backend.Application.DTOs.Admin;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class AdminProductImageModerationRequest
{
    public string? ModerationStatus { get; init; }

    public string? RejectionReason { get; init; }
}
