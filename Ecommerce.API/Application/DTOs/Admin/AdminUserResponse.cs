namespace Ecommerce_Backend.Application.DTOs.Admin;

public sealed record AdminUserResponse(
    Guid UserId,
    string? Email,
    IReadOnlyList<string> Roles,
    bool IsActive);
