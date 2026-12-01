using Ecommerce_Backend.Application.DTOs.Auth;
using Ecommerce_Backend.Application.Repositories.Interfaces.Buyer;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Domain.Entities.Identity;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using BuyerEntity = Ecommerce_Backend.Domain.Entities.Buyer.Buyer;

namespace Ecommerce_Backend.Application.Services.Implementations.Auth;

public sealed class GoogleBuyerSignInService(
    IGoogleIdTokenValidator tokenValidator,
    IGoogleChallengeService challengeService,
    UserManager<ApplicationUser> userManager,
    ApplicationDbContext dbContext,
    IBuyerRepository buyerRepository,
    IAuthSessionService sessionService,
    IJwtTokenService jwtTokenService) : IGoogleBuyerSignInService
{
    private const string Provider = "Google";

    public async Task<GoogleBuyerSignInResult?> SignInAsync(
        string? credential,
        string? browserBindingValue,
        CancellationToken cancellationToken = default)
    {
        var verified = await tokenValidator.VerifyAsync(credential, cancellationToken);
        if (verified is null || verified.GoogleSubjectId.Length > 450 ||
            !await challengeService.TryConsumeAsync(verified.Nonce, browserBindingValue, cancellationToken))
        {
            return null;
        }

        var user = await userManager.FindByLoginAsync(Provider, verified.GoogleSubjectId);
        if (user is null)
        {
            user = await ProvisionAsync(verified, cancellationToken);
            if (user is null)
            {
                // Another request may have committed this login while we were provisioning.
                dbContext.ChangeTracker.Clear();
                user = await userManager.FindByLoginAsync(Provider, verified.GoogleSubjectId);
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (user is null || string.IsNullOrWhiteSpace(user.SecurityStamp))
        {
            return null;
        }

        var stamp = user.SecurityStamp;
        var logins = await userManager.GetLoginsAsync(user);
        if (!logins.Any(login => login.LoginProvider == Provider &&
                                 login.ProviderKey == verified.GoogleSubjectId))
        {
            return null;
        }

        // The shared service checks the stamp, active status, lockout, exact role
        // and persisted Buyer profile under lock before it commits the session.
        var session = await sessionService.CreateSessionAsync(user.Id, UserRoles.Buyer, stamp, cancellationToken);
        if (session is null)
        {
            return null;
        }

        var token = jwtTokenService.IssueAccessToken(
            session.UserId, session.Role, session.SessionId, session.TokenVersion);
        return new GoogleBuyerSignInResult(
            new LoginResponse(session.UserId, session.Role, token.AccessToken, "Bearer", token.ExpiresInSeconds),
            session.RefreshCredential,
            session.AbsoluteExpiresAtUtc);
    }

    private async Task<ApplicationUser?> ProvisionAsync(
        GoogleIdTokenVerificationResult verified,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (verified.VerifiedEmail.Length > 256 ||
            await userManager.FindByEmailAsync(verified.VerifiedEmail) is not null)
        {
            return null;
        }

        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        var userId = Guid.NewGuid();
        var user = new ApplicationUser
        {
            Id = userId,
            UserName = $"google-{userId:N}",
            Email = verified.VerifiedEmail,
            EmailConfirmed = true
        };

        try
        {
            var created = await userManager.CreateAsync(user);
            cancellationToken.ThrowIfCancellationRequested();
            if (!created.Succeeded)
            {
                return null;
            }

            var assigned = await userManager.AddToRoleAsync(user, UserRoles.Buyer);
            cancellationToken.ThrowIfCancellationRequested();
            if (!assigned.Succeeded)
            {
                throw new InvalidOperationException("Unable to assign the Buyer role.");
            }

            var linked = await userManager.AddLoginAsync(user,
                new UserLoginInfo(Provider, verified.GoogleSubjectId, Provider));
            cancellationToken.ThrowIfCancellationRequested();
            if (!linked.Succeeded)
            {
                return null;
            }

            await buyerRepository.AddAsync(new BuyerEntity
            {
                ApplicationUserId = user.Id,
                FullName = verified.GoogleName
            }, cancellationToken);
        }
        catch (DbUpdateException exception) when (
            exception.InnerException is SqlException { Number: 2601 or 2627 })
        {
            // Identity and Buyer uniqueness constraints arbitrate concurrent inserts.
            // Disposal rolls back the losing transaction before resolving the login again.
            return null;
        }

        await transaction.CommitAsync(cancellationToken);
        return user;
    }
}
