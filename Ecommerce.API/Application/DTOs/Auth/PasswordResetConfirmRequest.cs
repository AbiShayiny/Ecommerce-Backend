namespace Ecommerce_Backend.Application.DTOs.Auth;

public sealed class PasswordResetConfirmRequest
{
    public string? Email { get; init; }
    public string? Token { get; init; }
    public string? NewPassword { get; init; }
    public string? ConfirmPassword { get; init; }
}
