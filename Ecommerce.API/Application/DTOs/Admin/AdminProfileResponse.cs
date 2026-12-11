namespace Ecommerce_Backend.Application.DTOs.Admin;

public sealed record AdminProfileResponse(
    Guid UserId,
    string? Email,
    string? PhoneNumber,
    string Role,
    bool IsActive);
