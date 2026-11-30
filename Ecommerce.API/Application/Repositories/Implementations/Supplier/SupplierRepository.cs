using Ecommerce_Backend.Application.Repositories.Interfaces.Supplier;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using SupplierEntity = Ecommerce_Backend.Domain.Entities.Supplier.Supplier;

namespace Ecommerce_Backend.Application.Repositories.Implementations.Supplier;

public sealed class SupplierRepository(ApplicationDbContext dbContext) : ISupplierRepository
{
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
