using System.Net.Mail;
using Ecommerce_Backend.Application.DTOs.Supplier;
using Ecommerce_Backend.Application.Repositories.Interfaces.Supplier;
using Ecommerce_Backend.Application.Services.Interfaces.Supplier;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Domain.Entities.Identity;
using Ecommerce_Backend.Domain.Enums.Supplier;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.AspNetCore.Identity;
using SupplierEntity = Ecommerce_Backend.Domain.Entities.Supplier.Supplier;

namespace Ecommerce_Backend.Application.Services.Implementations.Supplier;

public sealed class SupplierRegistrationService(
    ApplicationDbContext dbContext,
    UserManager<ApplicationUser> userManager,
    ISupplierRepository supplierRepository) : ISupplierRegistrationService
{
    public async Task<SupplierRegistrationResult> RegisterAsync(
        SupplierRegistrationRequest request,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!IsValid(request))
        {
            return new SupplierRegistrationResult(SupplierRegistrationStatus.InvalidRequest);
        }

        var email = request.Email.Trim();
        var existingUser = await userManager.FindByEmailAsync(email);
        cancellationToken.ThrowIfCancellationRequested();

        if (existingUser is not null)
        {
            return new SupplierRegistrationResult(SupplierRegistrationStatus.DuplicateEmail);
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
                return new SupplierRegistrationResult(
                    IsDuplicateEmailError(createResult)
                        ? SupplierRegistrationStatus.DuplicateEmail
                        : SupplierRegistrationStatus.InvalidRequest);
            }

            var roleResult = await userManager.AddToRoleAsync(user, UserRoles.Supplier);
            cancellationToken.ThrowIfCancellationRequested();

            if (!roleResult.Succeeded)
            {
                throw new InvalidOperationException("Unable to assign the Supplier role.");
            }

            var roles = await userManager.GetRolesAsync(user);
            cancellationToken.ThrowIfCancellationRequested();

            if (roles.Count != 1 || !string.Equals(roles[0], UserRoles.Supplier, StringComparison.Ordinal))
            {
                throw new InvalidOperationException("Supplier accounts must have exactly the Supplier role.");
            }

            var supplier = new SupplierEntity
            {
                OwnerContactName = request.FullName.Trim(),
                BusinessName = request.BusinessName.Trim(),
                ApplicationUserId = user.Id,
                Phone = request.MobileNumber.Trim(),
                Address = request.Address.Trim(),
                District = request.District.Trim()
            };

            // Supplier initializes ApprovalStatus to Pending; EF stores this enum as its integer value.
            if (supplier.ApprovalStatus != SupplierApprovalStatus.Pending)
            {
                throw new InvalidOperationException("New supplier profiles must begin pending approval.");
            }

            await supplierRepository.AddAsync(supplier, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();

            await transaction.CommitAsync(cancellationToken);
            return new SupplierRegistrationResult(SupplierRegistrationStatus.Succeeded, user.Id);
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

    private static bool IsValid(SupplierRegistrationRequest? request)
    {
        if (request is null ||
            string.IsNullOrWhiteSpace(request.FullName) || request.FullName.Trim().Length > 200 ||
            string.IsNullOrWhiteSpace(request.BusinessName) || request.BusinessName.Trim().Length > 200 ||
            string.IsNullOrWhiteSpace(request.Email) || request.Email.Trim().Length > 256 ||
            string.IsNullOrWhiteSpace(request.MobileNumber) || request.MobileNumber.Trim().Length > 32 ||
            string.IsNullOrWhiteSpace(request.Address) || request.Address.Trim().Length > 500 ||
            string.IsNullOrWhiteSpace(request.District) || request.District.Trim().Length > 100 ||
            string.IsNullOrEmpty(request.Password) || request.Password.Length is < 15 or > 128 ||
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
