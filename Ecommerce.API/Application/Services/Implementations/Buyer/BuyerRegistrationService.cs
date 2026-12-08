using System.Net.Mail;
using Ecommerce_Backend.Application.DTOs.Auth;
using Ecommerce_Backend.Application.Repositories.Interfaces.Buyer;
using Ecommerce_Backend.Application.Services.Interfaces.Buyer;
using Ecommerce_Backend.Domain.Constants;
using BuyerEntity = Ecommerce_Backend.Domain.Entities.Buyer.Buyer;
using Ecommerce_Backend.Domain.Entities.Identity;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.AspNetCore.Identity;

namespace Ecommerce_Backend.Application.Services.Implementations.Buyer;

public sealed class BuyerRegistrationService(
    ApplicationDbContext dbContext,
    UserManager<ApplicationUser> userManager,
    IBuyerRepository buyerRepository) : IBuyerRegistrationService
{
    public async Task<BuyerRegistrationResult> RegisterAsync(
        RegisterBuyerRequest request,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!IsValid(request))
        {
            return new BuyerRegistrationResult(BuyerRegistrationStatus.InvalidRequest);
        }

        var email = request.Email.Trim();
        var existingUser = await userManager.FindByEmailAsync(email);
        cancellationToken.ThrowIfCancellationRequested();

        if (existingUser is not null)
        {
            return new BuyerRegistrationResult(BuyerRegistrationStatus.DuplicateEmail);
        }

        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

        try
        {
            var user = new ApplicationUser
            {
                Id = Guid.NewGuid(),
                UserName = email,
                Email = email,
                PhoneNumber = request.MobileNumber.Trim(),
                IsActive = true
            };

            var createResult = await userManager.CreateAsync(user, request.Password);
            cancellationToken.ThrowIfCancellationRequested();

            if (!createResult.Succeeded)
            {
                await transaction.RollbackAsync(CancellationToken.None);
                return new BuyerRegistrationResult(
                    IsDuplicateEmailError(createResult)
                        ? BuyerRegistrationStatus.DuplicateEmail
                        : BuyerRegistrationStatus.InvalidRequest);
            }

            var roleResult = await userManager.AddToRoleAsync(user, UserRoles.Buyer);
            cancellationToken.ThrowIfCancellationRequested();

            if (!roleResult.Succeeded)
            {
                throw new InvalidOperationException("Unable to assign the Buyer role.");
            }

            var roles = await userManager.GetRolesAsync(user);
            cancellationToken.ThrowIfCancellationRequested();

            if (roles.Count != 1 || !string.Equals(roles[0], UserRoles.Buyer, StringComparison.Ordinal))
            {
                throw new InvalidOperationException("Buyer accounts must have exactly the Buyer role.");
            }

            var buyer = new BuyerEntity
            {
                FullName = request.FullName.Trim(),
                ApplicationUserId = user.Id,
                Phone = request.MobileNumber.Trim(),
                Address = request.Address.Trim(),
                District = request.District.Trim()
            };

            await buyerRepository.AddAsync(buyer, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();

            await transaction.CommitAsync(cancellationToken);
            return new BuyerRegistrationResult(BuyerRegistrationStatus.Succeeded, user.Id);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            await transaction.RollbackAsync(CancellationToken.None);
            throw;
        }
        catch
        {
            await transaction.RollbackAsync(CancellationToken.None);
            throw;
        }
    }

    private static bool IsValid(RegisterBuyerRequest? request)
    {
        if (request is null ||
            string.IsNullOrWhiteSpace(request.FullName) || request.FullName.Trim().Length > 200 ||
            string.IsNullOrWhiteSpace(request.Email) || request.Email.Trim().Length > 256 ||
            string.IsNullOrWhiteSpace(request.MobileNumber) || request.MobileNumber.Trim().Length > 32 ||
            string.IsNullOrWhiteSpace(request.Address) || request.Address.Trim().Length > 500 ||
            string.IsNullOrWhiteSpace(request.District) || request.District.Trim().Length > 100 ||
            string.IsNullOrEmpty(request.Password) || request.Password.Length is < Ecommerce_Backend.Domain.Constants.PasswordPolicy.MinimumLength or > Ecommerce_Backend.Domain.Constants.PasswordPolicy.MaximumLength ||
            !string.Equals(request.Password, request.ConfirmPassword, StringComparison.Ordinal))
        {
            return false;
        }

        var email = request.Email.Trim();
        return MailAddress.TryCreate(email, out var address) &&
            string.Equals(email, address.Address, StringComparison.Ordinal);
    }

    private static bool IsDuplicateEmailError(IdentityResult result) =>
        result.Errors.Any(error =>
            string.Equals(error.Code, nameof(IdentityErrorDescriber.DuplicateEmail), StringComparison.Ordinal) ||
            string.Equals(error.Code, nameof(IdentityErrorDescriber.DuplicateUserName), StringComparison.Ordinal));
}

