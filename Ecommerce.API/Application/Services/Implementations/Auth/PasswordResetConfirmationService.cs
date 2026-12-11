using System.Data;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Domain.Entities.Identity;
using Ecommerce_Backend.Infrastructure.Data;
using Ecommerce_Backend.Infrastructure.ExternalServices.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Ecommerce_Backend.Application.Services.Implementations.Auth;

public sealed class PasswordResetConfirmationService(
    ApplicationDbContext dbContext,
    UserManager<ApplicationUser> userManager,
    AuthSessionService authSessionService) : IPasswordResetConfirmationService
{
    public async Task<PasswordResetConfirmationResult> ConfirmAsync(
        string email,
        string token,
        string newPassword,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(token) ||
            token.Length > 4096 || string.IsNullOrEmpty(newPassword))
        {
            return PasswordResetConfirmationResult.InvalidReset();
        }

        var normalizedEmail = userManager.NormalizeEmail(email.Trim());
        if (string.IsNullOrWhiteSpace(normalizedEmail))
        {
            return PasswordResetConfirmationResult.InvalidReset();
        }

        // This locator read is deliberately outside the transaction. It only supplies
        // an ID; the locked row and normalized email below are authoritative.
        var candidateUserId = await dbContext.Users.AsNoTracking()
            .Where(user => user.NormalizedEmail == normalizedEmail)
            .Select(user => (Guid?)user.Id)
            .SingleOrDefaultAsync(cancellationToken);

        if (candidateUserId is null)
        {
            return PasswordResetConfirmationResult.InvalidReset();
        }

        await using var transaction = await dbContext.Database.BeginTransactionAsync(
            IsolationLevel.Serializable, cancellationToken);

        var user = await authSessionService.LockEligiblePasswordResetUserAsync(
            candidateUserId.Value, cancellationToken);

        if (user is null ||
            !user.IsActive ||
            string.IsNullOrWhiteSpace(user.PasswordHash) ||
            !string.Equals(user.NormalizedEmail, normalizedEmail, StringComparison.Ordinal))
        {
            return PasswordResetConfirmationResult.InvalidReset();
        }

        // Pass the token exactly as received. API 01 URL-encodes it in the link;
        // the browser/query parser decodes that once before submitting this JSON body.
        var tokenIsValid = await userManager.VerifyUserTokenAsync(
            user,
            PasswordResetDataProtectorTokenProvider.ProviderName,
            UserManager<ApplicationUser>.ResetPasswordTokenPurpose,
            token);
        cancellationToken.ThrowIfCancellationRequested();

        if (!tokenIsValid)
        {
            return PasswordResetConfirmationResult.InvalidReset();
        }

        // ResetPasswordAsync applies the configured ASP.NET Identity password
        // validators, hashes the password, advances the security stamp, and saves
        // through this same scoped DbContext and transaction.
        var reset = await userManager.ResetPasswordAsync(user, token, newPassword);
        cancellationToken.ThrowIfCancellationRequested();

        if (!reset.Succeeded)
        {
            var errors = reset.Errors.ToArray();
            if (errors.Length > 0 && errors.All(error =>
                    string.Equals(error.Code, "InvalidToken", StringComparison.Ordinal) ||
                    string.Equals(error.Code, "ConcurrencyFailure", StringComparison.Ordinal)))
            {
                return PasswordResetConfirmationResult.InvalidReset();
            }

            if (errors.Length > 0 && errors.All(error =>
                    error.Code.StartsWith("Password", StringComparison.Ordinal)))
            {
                return PasswordResetConfirmationResult.PasswordRejected();
            }

            throw new InvalidOperationException("Identity could not persist the password reset.");
        }

        user.TokenVersion = checked(user.TokenVersion + 1);
        await dbContext.SaveChangesAsync(cancellationToken);

        await authSessionService.RevokeAllUserSessionsAsync(
            user.Id, AuthSessionService.PasswordResetReason, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();

        await transaction.CommitAsync(cancellationToken);
        return PasswordResetConfirmationResult.Succeeded();
    }
}
