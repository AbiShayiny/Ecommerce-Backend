using Ecommerce_Backend.Application.Repositories.Interfaces.Supplier;
using Ecommerce_Backend.Domain.Entities.Supplier;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Ecommerce_Backend.Application.Repositories.Implementations.Supplier;

public sealed class SupplierCategoryRepository : ISupplierCategoryRepository
{
    private readonly ApplicationDbContext _dbContext;

    public SupplierCategoryRepository(ApplicationDbContext dbContext)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        _dbContext = dbContext;
    }

    public async Task<IReadOnlyList<SupplierCategory>> GetBySupplierIdAsync(
        int supplierId, CancellationToken cancellationToken)
    {
        return await _dbContext.Set<SupplierCategory>().AsNoTracking()
            .Where(association => association.SupplierId == supplierId)
            .OrderBy(association => association.CategoryId)
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<SupplierCategory>> GetTrackedBySupplierIdAsync(
        int supplierId, CancellationToken cancellationToken)
    {
        return await _dbContext.Set<SupplierCategory>().AsTracking()
            .Where(association => association.SupplierId == supplierId)
            .OrderBy(association => association.CategoryId)
            .ToListAsync(cancellationToken);
    }

    public Task AddRangeAsync(IEnumerable<SupplierCategory> associations, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(associations);
        cancellationToken.ThrowIfCancellationRequested();

        return _dbContext.Set<SupplierCategory>().AddRangeAsync(associations, cancellationToken);
    }

    public void RemoveRange(IEnumerable<SupplierCategory> associations)
    {
        ArgumentNullException.ThrowIfNull(associations);
        _dbContext.Set<SupplierCategory>().RemoveRange(associations);
    }

    public Task<int> SaveChangesAsync(CancellationToken cancellationToken)
    {
        return _dbContext.SaveChangesAsync(cancellationToken);
    }
}
