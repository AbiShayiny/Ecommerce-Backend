using System.Net;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Email;
using Ecommerce_Backend.Configuration;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Domain.Entities.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace Ecommerce_Backend.Application.Services.Implementations.Auth;

public sealed class PasswordResetRequestService(
    UserManager<ApplicationUser> userManager,
    IPasswordResetRequestThrottle throttle,
    IEmailSender emailSender,
    IOptions<PasswordResetOptions> options,
    TimeProvider timeProvider,
    ILogger<PasswordResetRequestService> logger) : IPasswordResetRequestService
{
    internal static readonly TimeSpan MinimumResponseTime = TimeSpan.FromMilliseconds(250);

    public async Task RequestAsync(string email, CancellationToken cancellationToken = default)
    {
        var startedAt = timeProvider.GetTimestamp();

        try
        {
            if (!emailSender.IsEnabled)
            {
                return;
            }

            cancellationToken.ThrowIfCancellationRequested();
            var normalizedEmail = userManager.NormalizeEmail(email.Trim());
            if (string.IsNullOrWhiteSpace(normalizedEmail) || !throttle.TryAcquire(normalizedEmail))
            {
                return;
            }

            var user = await userManager.FindByEmailAsync(normalizedEmail);
            cancellationToken.ThrowIfCancellationRequested();
            if (user is null ||
                !user.IsActive ||
                string.IsNullOrWhiteSpace(user.PasswordHash) ||
                string.IsNullOrWhiteSpace(user.Email) ||
                !string.Equals(userManager.NormalizeEmail(user.Email), normalizedEmail, StringComparison.Ordinal))
            {
                return;
            }

            var roles = await userManager.GetRolesAsync(user);
            cancellationToken.ThrowIfCancellationRequested();
            if (roles.Count != 1 || roles[0] is not (UserRoles.Buyer or UserRoles.Supplier or UserRoles.Admin))
            {
                return;
            }

            var resetOptions = options.Value;
            if (!PasswordResetOptions.IsTrustedResetUrl(resetOptions.FrontendResetUrl))
            {
                return;
            }

            var resetToken = await userManager.GeneratePasswordResetTokenAsync(user);
            cancellationToken.ThrowIfCancellationRequested();

            var resetLink = BuildResetLink(resetOptions.FrontendResetUrl, user.Email, resetToken);
            var textBody =
                "A password reset was requested for your account. Use the link below to continue. " +
                "If you did not request this, you can ignore this email.\n\n" + resetLink;
            var htmlBody =
                "<p>A password reset was requested for your account. Use the link below to continue.</p>" +
                "<p>If you did not request this, you can ignore this email.</p>" +
                $"<p><a href=\"{WebUtility.HtmlEncode(resetLink)}\">Reset your password</a></p>";

            // The recipient comes from the stored Identity account, never from request data.
            await emailSender.SendAsync(
                new EmailMessage(user.Email, "Reset your password", textBody, htmlBody),
                cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            // Do not attach exception details: mail libraries can include recipient data or message content.
            logger.LogWarning("Password reset request processing failed; sensitive details omitted.");
        }
        finally
        {
            var elapsed = timeProvider.GetElapsedTime(startedAt);
            if (elapsed < MinimumResponseTime)
            {
                await Task.Delay(MinimumResponseTime - elapsed, cancellationToken);
            }
        }
    }

    private static string BuildResetLink(string baseUrl, string email, string token)
    {
        var url = new UriBuilder(baseUrl)
        {
            Query = $"email={Uri.EscapeDataString(email)}&token={Uri.EscapeDataString(token)}"
        };
        return url.Uri.AbsoluteUri;
    }
}
