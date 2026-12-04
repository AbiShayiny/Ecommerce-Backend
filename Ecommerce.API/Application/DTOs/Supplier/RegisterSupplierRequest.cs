using Microsoft.AspNetCore.Http;

namespace Ecommerce_Backend.Application.DTOs.Supplier;

public sealed class RegisterSupplierRequest : SupplierApplicationFieldsRequest
{
    public string Email { get; init; } = string.Empty;
    public string Password { get; init; } = string.Empty;
    public string ConfirmPassword { get; init; } = string.Empty;
    public required IFormFile NicFrontDocument { get; init; }
    public required IFormFile NicBackDocument { get; init; }
}
