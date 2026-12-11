using Ecommerce_Backend.Application.Repositories.Interfaces.Supplier;
using Ecommerce_Backend.Domain.Entities.Supplier;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Ecommerce_Backend.Application.Repositories.Implementations.Supplier;

public sealed class SupplierIdentityDocumentRepository : ISupplierIdentityDocumentRepository
{
    private readonly ApplicationDbContext _dbContext;

    public SupplierIdentityDocumentRepository(ApplicationDbContext dbContext)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        _dbContext = dbContext;
    }

    public Task<SupplierIdentityDocument?> GetByIdAsync(int documentId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return _dbContext.Set<SupplierIdentityDocument>().AsNoTracking()
            .SingleOrDefaultAsync(document => document.Id == documentId, cancellationToken);
    }

    public Task<SupplierIdentityDocument?> GetBySupplierAndTypeAsync(
        int supplierId,
        SupplierIdentityDocumentType documentType,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return _dbContext.Set<SupplierIdentityDocument>().AsNoTracking()
            .SingleOrDefaultAsync(document => document.SupplierId == supplierId
                && document.DocumentType == documentType, cancellationToken);
    }

    public async Task<IReadOnlyList<SupplierIdentityDocument>> GetBySupplierIdAsync(
        int supplierId, CancellationToken cancellationToken)
    {
        return await _dbContext.Set<SupplierIdentityDocument>().AsNoTracking()
            .Where(document => document.SupplierId == supplierId)
            .OrderBy(document => document.DocumentType)
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<SupplierIdentityDocument>> GetTrackedBySupplierIdAsync(
        int supplierId, CancellationToken cancellationToken)
    {
        return await _dbContext.Set<SupplierIdentityDocument>().AsTracking()
            .Where(document => document.SupplierId == supplierId)
            .OrderBy(document => document.DocumentType)
            .ToListAsync(cancellationToken);
    }

    public Task AddRangeAsync(IEnumerable<SupplierIdentityDocument> documents, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(documents);
        cancellationToken.ThrowIfCancellationRequested();

        return _dbContext.Set<SupplierIdentityDocument>().AddRangeAsync(documents, cancellationToken);
    }

    public void RemoveRange(IEnumerable<SupplierIdentityDocument> documents)
    {
        ArgumentNullException.ThrowIfNull(documents);
        _dbContext.Set<SupplierIdentityDocument>().RemoveRange(documents);
    }

    public Task<int> SaveChangesAsync(CancellationToken cancellationToken)
    {
        return _dbContext.SaveChangesAsync(cancellationToken);
    }
}
