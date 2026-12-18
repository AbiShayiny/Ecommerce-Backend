using System.Data;
using System.Net.Mail;
using System.Security.Cryptography;
using System.Text.Encodings.Web;
using Ecommerce_Backend.Application.DTOs.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Domain.Entities.Identity;
using Ecommerce_Backend.Infrastructure.Data;
using Ecommerce_Backend.Infrastructure.ExternalServices.Email;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Ecommerce_Backend.Application.Services.Implementations.Auth;

public sealed class PasswordResetService(
    ApplicationDbContext dbContext,
    UserManager<ApplicationUser> userManager,
    IPasswordHasher<ApplicationUser> passwordHasher,
    IAuthSessionService authSessionService,
    IEmailSender emailSender,
    IOptions<PasswordResetOptions> resetOptions,
    TimeProvider timeProvider,
    ILogger<PasswordResetService> logger) : IPasswordResetService
{
    private const int TokenBytes = 32;
    private const int MaximumPasswordLength = 128;
    private const string ResetSubject = "Reset your BIDLIFY password";

    public async Task<PasswordResetRequestResult> RequestAsync(
        ForgotPasswordRequest request,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!TryNormalizeEmail(request?.Email, out var email, out var normalizedEmail))
        {
            return PasswordResetRequestResult.InvalidRequest;
        }

        var userId = await dbContext.Users.AsNoTracking()
            .Where(user => user.NormalizedEmail == normalizedEmail)
            .Select(user => (Guid?)user.Id)
            .SingleOrDefaultAsync(cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();

        // Unknown, inactive, and malformed accounts intentionally follow the
        // same externally visible response as eligible accounts.
        if (userId is null)
        {
            return PasswordResetRequestResult.Accepted;
        }

        if (!resetOptions.Value.IsValid(out _))
        {
            return PasswordResetRequestResult.EmailUnavailable;
        }

        var (token, tokenHash) = CreateToken();
        await using var transaction = await dbContext.Database.BeginTransactionAsync(
            IsolationLevel.Serializable, cancellationToken);

        var user = await LockUserAsync(userId.Value, cancellationToken);
        if (user is null || !user.IsActive ||
            !string.Equals(user.NormalizedEmail, normalizedEmail, StringComparison.Ordinal))
        {
            return PasswordResetRequestResult.Accepted;
        }

        var now = UtcNow();
        await dbContext.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE [dbo].[PasswordResetTokens]
            SET [ConsumedAtUtc] = {now}
            WHERE [UserId] = {user.Id} AND [ConsumedAtUtc] IS NULL;
            """, cancellationToken);

        dbContext.PasswordResetTokens.Add(new PasswordResetToken
        {
            TokenHash = tokenHash,
            UserId = user.Id,
            CreatedAtUtc = now,
            ExpiresAtUtc = now.AddMinutes(resetOptions.Value.TokenLifetimeMinutes)
        });

        var link = BuildResetLink(email, token, resetOptions.Value);
        try
        {
            await emailSender.SendAsync(
                email,
                ResetSubject,
                $"Use this secure link to reset your BIDLIFY password: {link}\n\n" +
                "This link expires automatically. If you did not request this, you can ignore this email.",
                $"<p>Use this secure link to reset your BIDLIFY password:</p>" +
                $"<p><a href=\"{HtmlEncoder.Default.Encode(link)}\">Reset password</a></p>" +
                "<p>This link expires automatically. If you did not request this, you can ignore this email.</p>",
                cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            logger.LogWarning(
                exception,
                "Password reset email delivery was unavailable. Request ID is not included at service level.");
            return PasswordResetRequestResult.EmailUnavailable;
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        CryptographicOperations.ZeroMemory(tokenHash);
        return PasswordResetRequestResult.Accepted;
    }

    public async Task<PasswordResetConfirmationResult> ResetAsync(
        ResetPasswordRequest request,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (request is null)
        {
            return PasswordResetConfirmationResult.InvalidToken;
        }

        if (!TryNormalizeEmail(request.Email, out _, out var normalizedEmail) ||
            !TryHashToken(request.Token, out var tokenHash))
        {
            return PasswordResetConfirmationResult.InvalidToken;
        }

        if (!IsPasswordShapeValid(request.NewPassword, request.ConfirmPassword))
        {
            return PasswordResetConfirmationResult.InvalidPassword;
        }

        await using var transaction = await dbContext.Database.BeginTransactionAsync(
            IsolationLevel.Serializable, cancellationToken);

        var token = await LockTokenAsync(tokenHash, cancellationToken);
        if (token is null)
        {
            CryptographicOperations.ZeroMemory(tokenHash);
            return PasswordResetConfirmationResult.InvalidToken;
        }

        var user = await LockUserAsync(token.UserId, cancellationToken);
        var now = UtcNow();
        if (user is null || !user.IsActive ||
            !string.Equals(user.NormalizedEmail, normalizedEmail, StringComparison.Ordinal) ||
            token.ConsumedAtUtc.HasValue || token.ExpiresAtUtc <= now)
        {
            CryptographicOperations.ZeroMemory(tokenHash);
            return PasswordResetConfirmationResult.InvalidToken;
        }

        dbContext.Users.Attach(user);
        var passwordValidation = await ValidatePasswordAsync(user, request.NewPassword);
        if (!passwordValidation)
        {
            CryptographicOperations.ZeroMemory(tokenHash);
            return PasswordResetConfirmationResult.InvalidPassword;
        }

        user.PasswordHash = passwordHasher.HashPassword(user, request.NewPassword);
        user.SecurityStamp = Guid.NewGuid().ToString("N");
        user.ConcurrencyStamp = Guid.NewGuid().ToString();
        var update = await userManager.UpdateAsync(user);
        if (!update.Succeeded)
        {
            CryptographicOperations.ZeroMemory(tokenHash);
            return PasswordResetConfirmationResult.Failed;
        }

        dbContext.PasswordResetTokens.Attach(token);
        token.ConsumedAtUtc = now;
        await authSessionService.RevokeAllUserSessionsAsync(
            user.Id, IAuthSessionService.PasswordResetReason, cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        CryptographicOperations.ZeroMemory(tokenHash);
        return PasswordResetConfirmationResult.Succeeded;
    }

    private async Task<bool> ValidatePasswordAsync(ApplicationUser user, string password)
    {
        foreach (var validator in userManager.PasswordValidators)
        {
            var result = await validator.ValidateAsync(userManager, user, password);
            if (!result.Succeeded)
            {
                return false;
            }
        }

        return true;
    }

    private Task<ApplicationUser?> LockUserAsync(Guid userId, CancellationToken cancellationToken) =>
        dbContext.Users.FromSqlInterpolated($"""
            SELECT * FROM [AspNetUsers] WITH (UPDLOCK, HOLDLOCK)
            WHERE [Id] = {userId}
            """).AsNoTracking().SingleOrDefaultAsync(cancellationToken);

    private Task<PasswordResetToken?> LockTokenAsync(
        byte[] tokenHash,
        CancellationToken cancellationToken) =>
        dbContext.PasswordResetTokens.FromSqlInterpolated($"""
            SELECT * FROM [dbo].[PasswordResetTokens] WITH (UPDLOCK, HOLDLOCK)
            WHERE [TokenHash] = {tokenHash}
            """).AsNoTracking().SingleOrDefaultAsync(cancellationToken);

    private DateTime UtcNow() =>
        DateTime.SpecifyKind(timeProvider.GetUtcNow().UtcDateTime, DateTimeKind.Utc);

    private static bool TryNormalizeEmail(
        string? value,
        out string email,
        out string normalizedEmail)
    {
        email = value?.Trim() ?? string.Empty;
        normalizedEmail = string.Empty;
        if (email.Length is 0 or > 256 ||
            !MailAddress.TryCreate(email, out var address) ||
            !string.Equals(email, address.Address, StringComparison.Ordinal))
        {
            return false;
        }

        normalizedEmail = email.ToUpperInvariant();
        return true;
    }

    private static bool IsPasswordShapeValid(string? password, string? confirmation) =>
        !string.IsNullOrEmpty(password) && password.Length is >= 15 and <= MaximumPasswordLength &&
        string.Equals(password, confirmation, StringComparison.Ordinal);

    private static (string Token, byte[] Hash) CreateToken()
    {
        var bytes = RandomNumberGenerator.GetBytes(TokenBytes);
        try
        {
            return (WebEncoders.Base64UrlEncode(bytes), SHA256.HashData(bytes));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
        }
    }

    private static bool TryHashToken(string? token, out byte[] hash)
    {
        hash = [];
        if (string.IsNullOrWhiteSpace(token) || token.Length > 4096)
        {
            return false;
        }

        byte[] bytes;
        try
        {
            bytes = WebEncoders.Base64UrlDecode(token);
        }
        catch (FormatException)
        {
            return false;
        }

        try
        {
            if (bytes.Length != TokenBytes ||
                !string.Equals(WebEncoders.Base64UrlEncode(bytes), token, StringComparison.Ordinal))
            {
                return false;
            }

            hash = SHA256.HashData(bytes);
            return true;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
        }
    }

    private static string BuildResetLink(
        string email,
        string token,
        PasswordResetOptions options)
    {
        if (!Uri.TryCreate(options.FrontendResetUrl, UriKind.Absolute, out var baseUrl) ||
            !string.Equals(baseUrl.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ||
            baseUrl.Fragment.Length > 0)
        {
            throw new InvalidOperationException(
                "PasswordReset:FrontendResetUrl must be an absolute HTTPS URL without a fragment.");
        }

        var separator = string.IsNullOrEmpty(baseUrl.Query) ? "?" : "&";
        return $"{baseUrl}{separator}email={Uri.EscapeDataString(email)}&token={Uri.EscapeDataString(token)}";
    }
}
