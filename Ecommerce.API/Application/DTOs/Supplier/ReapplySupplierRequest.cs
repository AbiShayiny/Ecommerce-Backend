using Microsoft.AspNetCore.Http;

namespace Ecommerce_Backend.Application.DTOs.Supplier;

/// <summary>
/// AccountEmail and Password are used only to verify the existing account. They never
/// update Identity fields; there is intentionally no user ID, role, or Identity phone field.
/// </summary>
public sealed class ReapplySupplierRequest : SupplierApplicationFieldsRequest
{
    public string AccountEmail { get; init; } = string.Empty;
    public string Password { get; init; } = string.Empty;
    public IFormFile? NicFrontDocument { get; init; }
    public IFormFile? NicBackDocument { get; init; }
}
