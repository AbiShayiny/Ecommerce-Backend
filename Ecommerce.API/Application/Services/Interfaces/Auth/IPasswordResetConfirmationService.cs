using System.Threading;
using System.Threading.Tasks;

namespace Ecommerce_Backend.Application.Services.Interfaces.Auth;

public interface IPasswordResetConfirmationService
{
    Task<PasswordResetConfirmationResult> ConfirmAsync(
        string email,
        string token,
        string newPassword,
        CancellationToken cancellationToken = default);
}

public enum PasswordResetConfirmationStatus
{
    Succeeded,
    InvalidReset,
    PasswordRejected
}

public sealed record PasswordResetConfirmationResult(PasswordResetConfirmationStatus Status)
{
    public static PasswordResetConfirmationResult Succeeded() => new(PasswordResetConfirmationStatus.Succeeded);
    public static PasswordResetConfirmationResult InvalidReset() => new(PasswordResetConfirmationStatus.InvalidReset);
    public static PasswordResetConfirmationResult PasswordRejected() => new(PasswordResetConfirmationStatus.PasswordRejected);
}
