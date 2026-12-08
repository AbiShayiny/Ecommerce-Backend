using System;
using System.Net.Mail;
using System.Threading;
using System.Threading.Tasks;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Domain.Entities.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Ecommerce_Backend.Infrastructure.Data.Seed;

public sealed class IdentityAdminSeeder(
    ApplicationDbContext dbContext,
    UserManager<ApplicationUser> userManager,
    RoleManager<IdentityRole<Guid>> roleManager)
{
    internal const int MinPasswordLength = PasswordPolicy.MinimumLength;
    internal const int MaxPasswordLength = PasswordPolicy.MaximumLength;

    public async Task<bool> SeedAsync(
        string email,
        string password,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        email = email.Trim();

        if (email.Length == 0 ||
            email.Length > 256 ||
            !MailAddress.TryCreate(email, out var address) ||
            !string.Equals(email, address.Address, StringComparison.Ordinal))
        {
            throw new ArgumentException("Enter a valid email address.", nameof(email));
        }

        if (password.Length is < MinPasswordLength or > MaxPasswordLength)
        {
            throw new ArgumentException(
                $"Enter a password of {MinPasswordLength} to {MaxPasswordLength} characters.", nameof(password));
        }

        await using var transaction =
            await dbContext.Database.BeginTransactionAsync(cancellationToken);

        var adminRole = await roleManager.FindByNameAsync(UserRoles.Admin);
        cancellationToken.ThrowIfCancellationRequested();

        if (adminRole?.Name != UserRoles.Admin)
        {
            throw new InvalidOperationException("Provision the Admin role with exact casing first.");
        }

        var existingUser = await userManager.FindByEmailAsync(email);
        cancellationToken.ThrowIfCancellationRequested();

        if (existingUser is not null)
        {
            var roles = await userManager.GetRolesAsync(existingUser);
            cancellationToken.ThrowIfCancellationRequested();

            if (existingUser.IsActive && roles.Count == 1 && roles[0] == UserRoles.Admin)
            {
                return false;
            }

            throw new InvalidOperationException("The email is already assigned to an ineligible account.");
        }

        var userId = Guid.NewGuid();
        var user = new ApplicationUser
        {
            Id = userId,
            UserName = userId.ToString("N"),
            Email = email,
            IsActive = true
        };

        var createResult = await userManager.CreateAsync(user, password);
        cancellationToken.ThrowIfCancellationRequested();

        if (!createResult.Succeeded)
        {
            throw new InvalidOperationException("Identity rejected account creation.");
        }

        var roleResult = await userManager.AddToRoleAsync(user, UserRoles.Admin);
        cancellationToken.ThrowIfCancellationRequested();

        if (!roleResult.Succeeded)
        {
            throw new InvalidOperationException("Identity rejected Admin role assignment.");
        }

        await transaction.CommitAsync(cancellationToken);
        return true;
    }
}
