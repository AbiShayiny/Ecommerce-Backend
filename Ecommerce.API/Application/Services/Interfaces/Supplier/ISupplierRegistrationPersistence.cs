using Ecommerce_Backend.Application.DTOs.Supplier;
using Ecommerce_Backend.Domain.Entities.Supplier;

namespace Ecommerce_Backend.Application.Services.Interfaces.Supplier;

/// <summary>Internal registration boundary. Never expose operation IDs or lock tokens as caller authorization.</summary>
public interface ISupplierRegistrationPersistence
{
    Task<bool> CategoriesEligibleAsync(IReadOnlyCollection<int> categoryIds, CancellationToken cancellationToken);
    Task ReserveAsync(SupplierRegistrationOperation operation,
        IReadOnlyList<SupplierRegistrationOperationDocument> documents, CancellationToken cancellationToken);
    Task<SupplierRegistrationResult> FinalizeAsync(RegisterSupplierRequest request,
        SupplierRegistrationOperationLockToken ownershipToken, CancellationToken cancellationToken);
}
