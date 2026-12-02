namespace Ecommerce_Backend.Application.DTOs.Buyer;

public sealed record BuyerProfileResponse(
    string? FullName, string? Email, string? Phone, string? Address, string? District);
