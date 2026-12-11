using System.Text.Json.Serialization;

namespace Ecommerce_Backend.Application.DTOs.Review;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
[JsonNumberHandling(JsonNumberHandling.Strict)]
public sealed class UpdateReviewRequest
{
    public int Rating { get; init; }
    public string? Comment { get; init; }
}
