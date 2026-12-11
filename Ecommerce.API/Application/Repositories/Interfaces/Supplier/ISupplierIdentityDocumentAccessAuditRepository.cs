using Ecommerce_Backend.Domain.Entities.Supplier;

namespace Ecommerce_Backend.Application.Repositories.Interfaces.Supplier;

public interface ISupplierIdentityDocumentAccessAuditRepository
{
    /// <summary>Appends and persists one access record; this repository exposes no update or delete operation.</summary>
    Task AppendAsync(SupplierIdentityDocumentAccessAudit audit, CancellationToken cancellationToken);
}
