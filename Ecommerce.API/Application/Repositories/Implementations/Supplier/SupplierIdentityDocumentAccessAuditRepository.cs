using Ecommerce_Backend.Application.Repositories.Interfaces.Supplier;
using Ecommerce_Backend.Domain.Entities.Supplier;
using Ecommerce_Backend.Infrastructure.Data;

namespace Ecommerce_Backend.Application.Repositories.Implementations.Supplier;

public sealed class SupplierIdentityDocumentAccessAuditRepository(ApplicationDbContext dbContext)
    : ISupplierIdentityDocumentAccessAuditRepository
{
    public async Task AppendAsync(
        SupplierIdentityDocumentAccessAudit audit,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(audit);
        cancellationToken.ThrowIfCancellationRequested();
        await dbContext.Set<SupplierIdentityDocumentAccessAudit>().AddAsync(audit, cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);
    }
}
