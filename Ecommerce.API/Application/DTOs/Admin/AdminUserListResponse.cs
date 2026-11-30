namespace Ecommerce_Backend.Application.DTOs.Admin;

public sealed record AdminUserListResponse(
    IReadOnlyList<AdminUserResponse> Items,
    int Page,
    int PageSize,
    int TotalCount);
