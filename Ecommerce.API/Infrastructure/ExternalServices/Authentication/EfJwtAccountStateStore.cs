using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Domain.Entities.Supplier;
using Ecommerce_Backend.Domain.Enums.Supplier;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Ecommerce_Backend.Infrastructure.ExternalServices.Authentication;

public sealed class EfJwtAccountStateStore(ApplicationDbContext dbContext) : IJwtAccountStateStore
{
    public Task<bool> IsActiveAsync(Guid userId, CancellationToken cancellationToken)
    {
        return dbContext.Users.AsNoTracking()
            .AnyAsync(user => user.Id == userId && user.IsActive, cancellationToken);
    }

    public async Task<bool> HasExactlySupplierRoleAsync(Guid userId, CancellationToken cancellationToken)
    {
        var roleNames = await (
            from userRole in dbContext.UserRoles.AsNoTracking()
            join role in dbContext.Roles.AsNoTracking()
                on userRole.RoleId equals role.Id
            where userRole.UserId == userId
            select role.Name)
            .ToListAsync(cancellationToken);

        return roleNames.Count == 1 &&
            string.Equals(roleNames[0], UserRoles.Supplier, StringComparison.Ordinal);
    }

    public Task<SupplierApprovalStatus?> GetSupplierApprovalStatusAsync(
        Guid userId, CancellationToken cancellationToken)
    {
        return dbContext.Set<Supplier>().AsNoTracking()
            .Where(supplier => supplier.ApplicationUserId == userId)
            .Select(supplier => (SupplierApprovalStatus?)supplier.ApprovalStatus)
            .SingleOrDefaultAsync(cancellationToken);
    }
}
