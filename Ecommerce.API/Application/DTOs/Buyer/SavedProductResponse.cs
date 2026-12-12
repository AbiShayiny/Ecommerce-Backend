namespace Ecommerce_Backend.Application.DTOs.Buyer;

public sealed record SavedProductResponse(
    int ProductId,
    string Name,
    string? Brand,
    decimal Price,
    bool IsInStock,
    int WarrantyDurationMonths,
    DateTime SavedAtUtc,
    string? ImageUrl,
    double? AverageRating,
    int ReviewCount);
