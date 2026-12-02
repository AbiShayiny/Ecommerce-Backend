using System.Data;
using Ecommerce_Backend.Application.Repositories.Interfaces.Supplier;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Domain.Entities.Supplier;
using Ecommerce_Backend.Domain.Enums.Supplier;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using SupplierEntity = Ecommerce_Backend.Domain.Entities.Supplier.Supplier;

namespace Ecommerce_Backend.Application.Repositories.Implementations.Supplier;

public sealed class SupplierRepository(ApplicationDbContext dbContext) : ISupplierRepository
{
    public async Task<SupplierEntity?> ReplaceCollectionInformationAsync(
        Guid applicationUserId, long tokenVersion, string address, string district, string? instructions,
        CancellationToken cancellationToken)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(
            IsolationLevel.Serializable, cancellationToken);

        // Match session validation's account, roles, and Supplier lock order.
        var user = await dbContext.Users.FromSqlInterpolated($"""
            SELECT * FROM [dbo].[AspNetUsers] WITH (UPDLOCK, HOLDLOCK) WHERE [Id] = {applicationUserId}
            """).AsNoTracking().SingleOrDefaultAsync(cancellationToken);
        if (user is null || !user.IsActive || user.TokenVersion != tokenVersion ||
            (user.LockoutEnabled && user.LockoutEnd >= DateTimeOffset.UtcNow))
        {
            return null;
        }

        var roles = await (from membership in dbContext.UserRoles
                           join role in dbContext.Roles on membership.RoleId equals role.Id
                           where membership.UserId == applicationUserId
                           select role.Name).ToListAsync(cancellationToken);
        if (roles.Count != 1 || roles[0] != UserRoles.Supplier)
        {
            return null;
        }

        var supplier = await dbContext.Suppliers.FromSqlInterpolated($"""
            SELECT * FROM [dbo].[Suppliers] WITH (UPDLOCK, HOLDLOCK)
            WHERE [ApplicationUserId] = {applicationUserId}
            """).SingleOrDefaultAsync(cancellationToken);
        if (supplier is null || supplier.ApprovalStatus != SupplierApprovalStatus.Approved)
        {
            return null;
        }

        if (supplier.ReplaceCollectionInformation(address, district, instructions, DateTimeOffset.UtcNow))
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return supplier;
    }

    public async Task<SupplierApprovalStatus?> ApplyApprovalDecisionAsync(
        SupplierApprovalAudit decision, CancellationToken cancellationToken)
    {
        var supplier = dbContext.Suppliers.Where(supplier => supplier.Id == decision.SupplierId);
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

        var updated = await supplier
            .Where(supplier => supplier.ApprovalStatus == SupplierApprovalStatus.Pending)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(supplier => supplier.ApprovalStatus, decision.NewStatus),
                cancellationToken);

        if (updated == 0)
        {
            var currentStatus = await supplier
                .Select(supplier => (SupplierApprovalStatus?)supplier.ApprovalStatus)
                .SingleOrDefaultAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return currentStatus;
        }

        dbContext.SupplierApprovalAudits.Add(decision);
        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return decision.NewStatus;
    }

    public async Task<SupplierEntity> AddAsync(
        SupplierEntity supplier,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(supplier);
        cancellationToken.ThrowIfCancellationRequested();

        await dbContext.Suppliers.AddAsync(supplier, cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);

        return supplier;
    }

    public Task<SupplierEntity?> GetByApplicationUserIdAsync(
        Guid applicationUserId,
        CancellationToken cancellationToken = default)
    {
        return dbContext.Suppliers
            .AsNoTracking()
            .SingleOrDefaultAsync(
                supplier => supplier.ApplicationUserId == applicationUserId,
                cancellationToken);
    }
}
