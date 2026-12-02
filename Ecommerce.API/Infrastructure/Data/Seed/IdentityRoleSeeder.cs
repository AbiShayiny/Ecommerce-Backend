using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Ecommerce_Backend.Domain.Constants;
using Microsoft.AspNetCore.Identity;

namespace Ecommerce_Backend.Infrastructure.Data.Seed;

public sealed class IdentityRoleSeeder
{
    private static readonly string[] SupportedRoles =
    {
        UserRoles.Buyer,
        UserRoles.Supplier,
        UserRoles.Admin
    };

    private readonly RoleManager<IdentityRole<Guid>> _roleManager;

    public IdentityRoleSeeder(RoleManager<IdentityRole<Guid>> roleManager)
    {
        _roleManager = roleManager;
    }

    public async Task SeedAsync(CancellationToken cancellationToken = default)
    {
        foreach (var roleName in SupportedRoles)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var existingRole = await _roleManager.FindByNameAsync(roleName);
            cancellationToken.ThrowIfCancellationRequested();

            if (existingRole is not null)
            {
                if (!string.Equals(existingRole.Name, roleName, StringComparison.Ordinal))
                {
                    throw new InvalidOperationException(
                        $"The existing Identity role for '{roleName}' does not use the required name casing.");
                }

                continue;
            }

            var result = await _roleManager.CreateAsync(new IdentityRole<Guid>
            {
                Id = Guid.NewGuid(),
                Name = roleName
            });

            if (!result.Succeeded)
            {
                var errorCodes = string.Join(", ", result.Errors.Select(error => error.Code));

                throw new InvalidOperationException(
                    $"Failed to provision Identity role '{roleName}'. Identity error codes: {errorCodes}.");
            }

            cancellationToken.ThrowIfCancellationRequested();
        }
    }
}
