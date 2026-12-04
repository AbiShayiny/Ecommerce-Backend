namespace Ecommerce_Backend.Application.DTOs.Auth;

public sealed record PasswordResetResponse(string Message)
{
    public const string GenericMessage =
        "If an eligible account exists, password reset instructions will be sent.";

    public static PasswordResetResponse Generic() => new(GenericMessage);
}
