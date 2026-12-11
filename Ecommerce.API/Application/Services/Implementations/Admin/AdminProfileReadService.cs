using Ecommerce_Backend.Application.DTOs.Admin;
using Ecommerce_Backend.Application.Services.Interfaces.Admin;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Domain.Entities.Identity;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Ecommerce_Backend.Application.Services.Implementations.Admin;

public sealed class AdminProfileReadService(
    ApplicationDbContext dbContext,
    UserManager<ApplicationUser> userManager) : IAdminProfileReadService
{
    public async Task<AdminProfileReadResult> GetOwnProfileAsync(
        AuthenticatedJwtAccount account, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(account);
        cancellationToken.ThrowIfCancellationRequested();

        if (account.UserId == Guid.Empty)
        {
            return new(AdminProfileReadOutcome.Unauthenticated);
        }

        var normalizedAdminRole = userManager.NormalizeName(UserRoles.Admin);
        var user = await dbContext.Users
            .AsNoTracking()
            .Where(candidate => candidate.Id == account.UserId)
            .Select(candidate => new
            {
                candidate.Id,
                candidate.Email,
                candidate.PhoneNumber,
                candidate.IsActive,
                HasAdminRole = (
                    from membership in dbContext.UserRoles
                    join role in dbContext.Roles on membership.RoleId equals role.Id
                    where membership.UserId == candidate.Id &&
                          role.NormalizedName == normalizedAdminRole
                    select role.Id).Any()
            })
            .SingleOrDefaultAsync(cancellationToken);

        if (user is null || !user.IsActive)
        {
            return new(AdminProfileReadOutcome.Unauthenticated);
        }

        if (!user.HasAdminRole)
        {
            return new(AdminProfileReadOutcome.AccessDenied);
        }

        return new(
            AdminProfileReadOutcome.Succeeded,
            new AdminProfileResponse(
                user.Id,
                user.Email,
                user.PhoneNumber,
                UserRoles.Admin,
                user.IsActive));
    }
}
