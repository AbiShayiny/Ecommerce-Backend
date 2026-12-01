using Ecommerce_Backend.Application.Repositories.Interfaces.Supplier;
using Ecommerce_Backend.Domain.Entities.Supplier;
using Ecommerce_Backend.Domain.Enums.Supplier;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using SupplierEntity = Ecommerce_Backend.Domain.Entities.Supplier.Supplier;

namespace Ecommerce_Backend.Application.Repositories.Implementations.Supplier;

public sealed class SupplierRepository(ApplicationDbContext dbContext) : ISupplierRepository
{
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
