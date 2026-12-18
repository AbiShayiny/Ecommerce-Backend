namespace Ecommerce_Backend.Application.DTOs.Review;

public sealed class ReviewWriteRequest
{
    public int ProductId { get; init; }
    public int Rating { get; init; }
    public string? Comment { get; init; }
}
