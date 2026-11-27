namespace Ecommerce_Backend.Application.DTOs.Auth;

public sealed class RegisterBuyerRequest
{
    public string FullName { get; init; } = string.Empty;
    public string Email { get; init; } = string.Empty;
    public string MobileNumber { get; init; } = string.Empty;
    public string Password { get; init; } = string.Empty;
    public string ConfirmPassword { get; init; } = string.Empty;
    public string Address { get; init; } = string.Empty;
}
