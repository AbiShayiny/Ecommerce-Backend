using Ecommerce_Backend.Application.DTOs.Auth;

namespace Ecommerce_Backend.Application.Services.Interfaces.Auth;

public interface IPasswordResetService
{
    Task<PasswordResetRequestResult> RequestAsync(
        ForgotPasswordRequest request,
        CancellationToken cancellationToken = default);

    Task<PasswordResetConfirmationResult> ResetAsync(
        ResetPasswordRequest request,
        CancellationToken cancellationToken = default);
}

public enum PasswordResetRequestResult
{
    Accepted,
    EmailUnavailable,
    InvalidRequest
}

public enum PasswordResetConfirmationResult
{
    Succeeded,
    InvalidToken,
    InvalidPassword,
    EmailUnavailable,
    Failed
}
