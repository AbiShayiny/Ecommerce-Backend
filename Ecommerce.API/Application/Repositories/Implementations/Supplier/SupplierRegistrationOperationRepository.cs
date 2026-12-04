using Ecommerce_Backend.Application.Repositories.Interfaces.Supplier;
using Ecommerce_Backend.Domain.Entities.Supplier;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Ecommerce_Backend.Application.Repositories.Implementations.Supplier;

public sealed class SupplierRegistrationOperationRepository : ISupplierRegistrationOperationRepository
{
    private readonly ApplicationDbContext _dbContext;

    public SupplierRegistrationOperationRepository(ApplicationDbContext dbContext)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        _dbContext = dbContext;
    }

    public Task<SupplierRegistrationOperation?> GetByIdAsync(Guid operationId, CancellationToken cancellationToken)
    {
        return _dbContext.Set<SupplierRegistrationOperation>().AsNoTracking()
            .SingleOrDefaultAsync(operation => operation.Id == operationId, cancellationToken);
    }

    public Task<SupplierRegistrationOperation?> GetTrackedByIdAsync(Guid operationId, CancellationToken cancellationToken)
    {
        return _dbContext.Set<SupplierRegistrationOperation>().AsTracking()
            .SingleOrDefaultAsync(operation => operation.Id == operationId, cancellationToken);
    }

    public async Task<IReadOnlyList<SupplierRegistrationOperationDocument>> GetDocumentsByOperationIdAsync(
        Guid operationId, CancellationToken cancellationToken)
    {
        return await _dbContext.Set<SupplierRegistrationOperationDocument>().AsNoTracking()
            .Where(document => document.OperationId == operationId)
            .OrderBy(document => document.DocumentType)
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<SupplierRegistrationOperationDocument>> GetTrackedDocumentsByOperationIdAsync(
        Guid operationId, CancellationToken cancellationToken)
    {
        return await _dbContext.Set<SupplierRegistrationOperationDocument>().AsTracking()
            .Where(document => document.OperationId == operationId)
            .OrderBy(document => document.DocumentType)
            .ToListAsync(cancellationToken);
    }

    public Task<SupplierRegistrationOperationDocument?> GetDocumentByStorageKeyAsync(
        string storageKey, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(storageKey);

        return _dbContext.Set<SupplierRegistrationOperationDocument>().AsNoTracking()
            .SingleOrDefaultAsync(document => document.StorageKey == storageKey, cancellationToken);
    }

    public async Task AddAsync(SupplierRegistrationOperation operation, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(operation);
        cancellationToken.ThrowIfCancellationRequested();

        await _dbContext.Set<SupplierRegistrationOperation>().AddAsync(operation, cancellationToken);
    }

    public Task AddDocumentsAsync(IEnumerable<SupplierRegistrationOperationDocument> documents, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(documents);
        cancellationToken.ThrowIfCancellationRequested();

        return _dbContext.Set<SupplierRegistrationOperationDocument>().AddRangeAsync(documents, cancellationToken);
    }

    public Task<int> SaveChangesAsync(CancellationToken cancellationToken)
    {
        return _dbContext.SaveChangesAsync(cancellationToken);
    }
}
