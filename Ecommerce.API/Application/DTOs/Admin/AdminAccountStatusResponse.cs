namespace Ecommerce_Backend.Application.DTOs.Admin;

public sealed record AdminAccountStatusResponse(Guid UserId, bool IsActive);
