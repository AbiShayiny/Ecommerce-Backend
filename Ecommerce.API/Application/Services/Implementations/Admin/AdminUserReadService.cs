using Ecommerce_Backend.Application.DTOs.Admin;
using Ecommerce_Backend.Application.Services.Interfaces.Admin;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Domain.Entities.Identity;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Ecommerce_Backend.Application.Services.Implementations.Admin;

public sealed class AdminUserReadService(
    ApplicationDbContext dbContext,
    UserManager<ApplicationUser> userManager) : IAdminUserReadService
{
    public async Task<AdminUserListResponse> ListAsync(
        AdminUserListQuery query, CancellationToken cancellationToken)
    {
        var memberships =
            from membership in dbContext.UserRoles
            join role in dbContext.Roles on membership.RoleId equals role.Id
            select new { membership.UserId, role.Name, role.NormalizedName };

        var buyerRole = userManager.NormalizeName(UserRoles.Buyer);
        var supplierRole = userManager.NormalizeName(UserRoles.Supplier);
        var adminRole = userManager.NormalizeName(UserRoles.Admin);

        var users = dbContext.Users.AsNoTracking()
            .Where(user => memberships.Any(membership =>
                membership.UserId == user.Id &&
                (membership.NormalizedName == buyerRole || membership.NormalizedName == supplierRole)))
            .Where(user => !memberships.Any(membership =>
                membership.UserId == user.Id && membership.NormalizedName == adminRole));

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var search = userManager.NormalizeEmail(query.Search.Trim())!;
            users = users.Where(user =>
                user.NormalizedEmail != null && user.NormalizedEmail.Contains(search));
        }

        if (query.Role is not null)
        {
            var role = userManager.NormalizeName(query.Role);
            users = users.Where(user => memberships.Any(membership =>
                membership.UserId == user.Id && membership.NormalizedName == role));
        }

        if (query.IsActive is bool isActive)
        {
            users = users.Where(user => user.IsActive == isActive);
        }

        var totalCount = await users.CountAsync(cancellationToken);
        var offset = ((long)query.Page - 1) * query.PageSize;

        if (offset >= totalCount)
        {
            return new AdminUserListResponse([], query.Page, query.PageSize, totalCount);
        }

        var pageUsers = await users
            .OrderBy(user => user.NormalizedEmail)
            .ThenBy(user => user.Id)
            .Skip((int)offset)
            .Take(query.PageSize)
            .Select(user => new { user.Id, user.Email, user.IsActive })
            .ToListAsync(cancellationToken);

        var userIds = pageUsers.Select(user => user.Id).ToArray();
        var pageRoles = await memberships
            .Where(membership => userIds.Contains(membership.UserId))
            .ToListAsync(cancellationToken);

        var rolesByUser = pageRoles.ToLookup(role => role.UserId);
        var items = pageUsers
            .Where(user => rolesByUser[user.Id].Any(role =>
                role.NormalizedName == buyerRole || role.NormalizedName == supplierRole))
            .Where(user => !rolesByUser[user.Id].Any(role => role.NormalizedName == adminRole))
            .Select(user => new AdminUserResponse(
                user.Id,
                user.Email,
                rolesByUser[user.Id].Where(role => role.Name != null)
                    .Select(role => role.Name!).Order(StringComparer.Ordinal).ToArray(),
                user.IsActive))
            .ToArray();

        return new AdminUserListResponse(items, query.Page, query.PageSize, totalCount);
    }

    public async Task<AdminUserResponse?> GetByIdAsync(
        Guid userId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var user = await userManager.FindByIdAsync(userId.ToString("D"));
        cancellationToken.ThrowIfCancellationRequested();

        if (user is null)
        {
            return null;
        }

        var roles = await userManager.GetRolesAsync(user);
        cancellationToken.ThrowIfCancellationRequested();

        if (roles.Contains(UserRoles.Admin, StringComparer.OrdinalIgnoreCase) ||
            (!roles.Contains(UserRoles.Buyer, StringComparer.OrdinalIgnoreCase) &&
             !roles.Contains(UserRoles.Supplier, StringComparer.OrdinalIgnoreCase)))
        {
            return null;
        }

        return new AdminUserResponse(
            user.Id, user.Email, roles.Order(StringComparer.Ordinal).ToArray(), user.IsActive);
    }
}
