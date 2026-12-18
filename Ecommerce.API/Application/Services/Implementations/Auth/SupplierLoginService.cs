using System.Net.Mail;
using Ecommerce_Backend.Application.DTOs.Auth;
using Ecommerce_Backend.Application.Repositories.Interfaces.Supplier;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Domain.Entities.Identity;
using Ecommerce_Backend.Domain.Enums.Supplier;
using Microsoft.AspNetCore.Identity;

namespace Ecommerce_Backend.Application.Services.Implementations.Auth;

public sealed class SupplierLoginService(
    UserManager<ApplicationUser> userManager,
    SignInManager<ApplicationUser> signInManager,
    ISupplierRepository supplierRepository,
    IJwtTokenService jwtTokenService,
    IAuthSessionService authSessionService) : ISupplierLoginService, ISupplierReapplicationCredentialVerifier
{
    public async Task<SupplierReapplicationCredentialResult> VerifyAsync(
        string email,
        string password,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var normalizedEmail = email?.Trim();
        if (string.IsNullOrEmpty(normalizedEmail) || string.IsNullOrEmpty(password)
            || !MailAddress.TryCreate(normalizedEmail, out var address)
            || !string.Equals(normalizedEmail, address.Address, StringComparison.Ordinal))
        {
            return Credential(SupplierReapplicationCredentialOutcome.InvalidCredentials);
        }

        var user = await userManager.FindByEmailAsync(normalizedEmail);
        cancellationToken.ThrowIfCancellationRequested();
        if (user is null || await userManager.IsLockedOutAsync(user))
        {
            return Credential(SupplierReapplicationCredentialOutcome.InvalidCredentials);
        }

        // Verify before returning account eligibility so the endpoint does not reveal
        // account existence, activity, or role to callers with an incorrect password.
        var passwordCheck = await signInManager.CheckPasswordSignInAsync(
            user, password, lockoutOnFailure: true);
        cancellationToken.ThrowIfCancellationRequested();
        if (!passwordCheck.Succeeded)
        {
            return Credential(SupplierReapplicationCredentialOutcome.InvalidCredentials);
        }

        if (!user.IsActive)
        {
            return Credential(SupplierReapplicationCredentialOutcome.InactiveAccount);
        }

        var roles = await userManager.GetRolesAsync(user);
        cancellationToken.ThrowIfCancellationRequested();
        return roles.Count == 1 && string.Equals(roles[0], UserRoles.Supplier, StringComparison.Ordinal)
            ? new SupplierReapplicationCredentialResult(
                SupplierReapplicationCredentialOutcome.Verified, user.Id)
            : Credential(SupplierReapplicationCredentialOutcome.WrongRole);
    }

    public async Task<SupplierLoginResult> LoginAsync(
        LoginRequest request, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var email = request?.Email?.Trim();
        var password = request?.Password;
        if (string.IsNullOrEmpty(email) ||
            !MailAddress.TryCreate(email, out var address) ||
            !string.Equals(email, address.Address, StringComparison.Ordinal))
        {
            return InvalidCredentials("EmptyOrInvalidIdentifier");
        }

        if (string.IsNullOrEmpty(password))
        {
            return InvalidCredentials("EmptyPassword");
        }

        var user = await userManager.FindByEmailAsync(email);
        cancellationToken.ThrowIfCancellationRequested();
        if (user is null)
        {
            return InvalidCredentials("UserNotFound");
        }

        if (!user.IsActive)
        {
            return InvalidCredentials("InactiveUser");
        }

        var isLockedOut = await userManager.IsLockedOutAsync(user);
        cancellationToken.ThrowIfCancellationRequested();
        if (isLockedOut)
        {
            return InvalidCredentials("AccountLockedOut");
        }

        var verifiedSecurityStamp = user.SecurityStamp;

        var roles = await userManager.GetRolesAsync(user);
        cancellationToken.ThrowIfCancellationRequested();
        if (roles.Count != 1 || !string.Equals(roles[0], UserRoles.Supplier, StringComparison.Ordinal))
        {
            return InvalidCredentials("SupplierRoleMismatch");
        }

        var passwordCheck = await signInManager.CheckPasswordSignInAsync(
            user, password, lockoutOnFailure: true);
        cancellationToken.ThrowIfCancellationRequested();
        if (passwordCheck.IsLockedOut)
        {
            return InvalidCredentials("AccountLockedOut");
        }

        if (passwordCheck.IsNotAllowed)
        {
            return InvalidCredentials("SignInNotAllowed");
        }

        if (!passwordCheck.Succeeded)
        {
            return InvalidCredentials("PasswordRejected");
        }

        if (string.IsNullOrWhiteSpace(verifiedSecurityStamp))
        {
            return InvalidCredentials("MissingSecurityStamp");
        }

        if (!string.Equals(user.SecurityStamp, verifiedSecurityStamp, StringComparison.Ordinal))
        {
            return InvalidCredentials("SecurityStampChanged");
        }

        var supplier = await supplierRepository.GetByApplicationUserIdAsync(user.Id, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        if (supplier is null)
        {
            return InvalidCredentials("SupplierProfileMissing");
        }

        if (supplier.ApprovalStatus == SupplierApprovalStatus.Pending)
        {
            return new SupplierLoginResult(SupplierLoginOutcome.Pending,
                DiagnosticReasonCode: "ApprovalPending");
        }

        if (supplier.ApprovalStatus == SupplierApprovalStatus.Rejected)
        {
            if (string.IsNullOrWhiteSpace(supplier.RejectionReason))
            {
                return InvalidCredentials("RejectedWithoutReason");
            }

            return new SupplierLoginResult(
                SupplierLoginOutcome.Rejected,
                RejectionReason: supplier.RejectionReason,
                DiagnosticReasonCode: "SupplierRejected");
        }

        if (supplier.ApprovalStatus != SupplierApprovalStatus.Approved)
        {
            return InvalidCredentials("UnsupportedApprovalStatus");
        }

        var session = await authSessionService.CreateSessionAsync(
            user.Id, UserRoles.Supplier, verifiedSecurityStamp, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        if (session is null)
        {
            return InvalidCredentials("SessionCreationRejected");
        }

        var token = jwtTokenService.IssueAccessToken(
            user.Id, UserRoles.Supplier, session.SessionId, session.TokenVersion);
        var response = new LoginResponse(
            user.Id,
            UserRoles.Supplier,
            token.AccessToken,
            "Bearer",
            token.ExpiresInSeconds);

        return new SupplierLoginResult(SupplierLoginOutcome.Authenticated, response,
            RefreshCredential: session.RefreshCredential, RefreshExpiresAtUtc: session.AbsoluteExpiresAtUtc);
    }

    private static SupplierLoginResult InvalidCredentials(string reasonCode) =>
        new(SupplierLoginOutcome.InvalidCredentials, DiagnosticReasonCode: reasonCode);

    private static SupplierReapplicationCredentialResult Credential(
        SupplierReapplicationCredentialOutcome outcome) => new(outcome);
}
