using Ecommerce_Backend.Application.Repositories.Interfaces.Supplier;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using SupplierEntity = Ecommerce_Backend.Domain.Entities.Supplier.Supplier;

namespace Ecommerce_Backend.Application.Repositories.Implementations.Supplier;

public sealed class SupplierRepository : ISupplierRepository
{
    private readonly ApplicationDbContext _dbContext;

    public SupplierRepository(ApplicationDbContext dbContext)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        _dbContext = dbContext;
    }

    public async Task<SupplierEntity> AddAsync(
        SupplierEntity supplier,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(supplier);
        cancellationToken.ThrowIfCancellationRequested();

        await _dbContext.Set<SupplierEntity>().AddAsync(supplier, cancellationToken);
        await _dbContext.SaveChangesAsync(cancellationToken);
        return supplier;
    }

    public Task<SupplierEntity?> GetByApplicationUserIdAsync(
        Guid applicationUserId,
        CancellationToken cancellationToken)
    {
        return _dbContext.Set<SupplierEntity>()
            .AsNoTracking()
            .SingleOrDefaultAsync(supplier => supplier.ApplicationUserId == applicationUserId, cancellationToken);
    }
}
