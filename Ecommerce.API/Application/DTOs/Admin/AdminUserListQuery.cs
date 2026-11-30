using System.ComponentModel.DataAnnotations;
using Ecommerce_Backend.Domain.Constants;

namespace Ecommerce_Backend.Application.DTOs.Admin;

public sealed class AdminUserListQuery
{
    public string? Search { get; init; }

    [RegularExpression(UserRoles.Buyer + "|" + UserRoles.Supplier)]
    public string? Role { get; init; }

    public bool? IsActive { get; init; }

    [Range(1, int.MaxValue)]
    public int Page { get; init; } = 1;

    [Range(1, 100)]
    public int PageSize { get; init; } = 25;
}
