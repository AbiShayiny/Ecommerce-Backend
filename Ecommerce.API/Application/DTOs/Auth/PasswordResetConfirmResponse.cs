namespace Ecommerce_Backend.Application.DTOs.Auth;

public sealed record PasswordResetConfirmResponse(string Message)
{
    public const string SuccessMessage = "Password reset successfully. Please sign in again.";

    public static PasswordResetConfirmResponse Success() => new(SuccessMessage);
}
