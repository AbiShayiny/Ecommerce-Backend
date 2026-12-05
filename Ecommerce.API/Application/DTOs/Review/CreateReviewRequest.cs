using System.Text.Json.Serialization;

namespace Ecommerce_Backend.Application.DTOs.Review;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
[JsonNumberHandling(JsonNumberHandling.Strict)]
public sealed class CreateReviewRequest
{
    public int ProductId { get; init; }
    public int Rating { get; init; }
    public string? Comment { get; init; }
}
