
using System;
using System.Net.Mail;
using System.Threading;
using System.Threading.Tasks;
using Ecommerce_Backend.Application.DTOs.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Domain.Entities.Identity;
using Microsoft.AspNetCore.Identity;

namespace Ecommerce_Backend.Application.Services.Implementations.Auth;

public sealed class PasswordLoginService(
    UserManager<ApplicationUser> userManager,
    SignInManager<ApplicationUser> signInManager,
    IJwtTokenService jwtTokenService,
    IAuthSessionService authSessionService) : IPasswordLoginService
{
    public async Task<PasswordLoginResult?> LoginAsync(
        LoginRequest request,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var email = request?.Email?.Trim();
        var password = request?.Password;

        if (string.IsNullOrEmpty(email) ||
            string.IsNullOrEmpty(password) ||
            !MailAddress.TryCreate(email, out var address) ||
            !string.Equals(email, address.Address, StringComparison.Ordinal))
        {
            return null;
        }

        var user = await userManager.FindByEmailAsync(email);
        cancellationToken.ThrowIfCancellationRequested();

        if (user is null || !user.IsActive)
        {
            return null;
        }

        var tokenVersion = user.TokenVersion;

        var isLockedOut = await userManager.IsLockedOutAsync(user);
        cancellationToken.ThrowIfCancellationRequested();

        if (isLockedOut)
        {
            return null;
        }

        var roles = await userManager.GetRolesAsync(user);
        cancellationToken.ThrowIfCancellationRequested();

        if (roles.Count != 1 ||
            roles[0] is not (UserRoles.Admin or UserRoles.Supplier or UserRoles.Buyer))
        {
            return null;
        }

        var authenticatedRole = roles[0];
        var authenticatedStamp = user.SecurityStamp;
        if (string.IsNullOrWhiteSpace(authenticatedStamp))
        {
            return null;
        }

        var result = await signInManager.CheckPasswordSignInAsync(
            user, password, lockoutOnFailure: true);
        cancellationToken.ThrowIfCancellationRequested();

        if (!result.Succeeded ||
            !string.Equals(authenticatedStamp, user.SecurityStamp, StringComparison.Ordinal))
        {
            return null;
        }

        var session = await authSessionService.CreateSessionAsync(
            user.Id, authenticatedRole, authenticatedStamp, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();

        if (session is null)
        {
            return null;
        }

        var token = jwtTokenService.IssueAccessToken(
    session.UserId,
    session.Role,
    session.SessionId,
    session.TokenVersion);

        return new PasswordLoginResult
        {
            Response = new LoginResponse(
                session.UserId,
                session.Role,
                token.AccessToken,
                "Bearer",
                token.ExpiresInSeconds),
            RefreshCredential = session.RefreshCredential,
            RefreshExpiresAtUtc = session.AbsoluteExpiresAtUtc
        };
    }
}
