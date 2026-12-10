using Ecommerce_Backend.Application.DTOs.Supplier;
using Ecommerce_Backend.Application.Repositories.Interfaces.Supplier;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Supplier;

namespace Ecommerce_Backend.Application.Services.Implementations.Supplier;

public sealed class SupplierCollectionInformationService(ISupplierRepository suppliers)
    : ISupplierCollectionInformationService
{
    public async Task<SupplierCollectionInformationResponse?> GetAsync(
        AuthenticatedJwtAccount account, CancellationToken cancellationToken)
    {
        var supplier = await suppliers.GetCollectionInformationAsync(
            account.UserId, account.TokenVersion, cancellationToken);
        return supplier is null ? null : new(
            supplier.CollectionAddress ?? string.Empty, supplier.CollectionDistrict ?? string.Empty,
            supplier.CollectionInstructions, supplier.CollectionDetailsAttestedAtUtc?.UtcDateTime, supplier.RowVersion);
    }

    public async Task<SupplierCollectionUpdateResult> ReplaceAsync(
        AuthenticatedJwtAccount account, SupplierCollectionInformationRequest request, byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        var result = await suppliers.ReplaceCollectionInformationVersionedAsync(
            account.UserId, account.TokenVersion, expectedRowVersion, request.CollectionAddress!,
            request.CollectionDistrict!, request.CollectionInstructions, cancellationToken);
        if (result.VersionConflict) return new(SupplierCollectionUpdateOutcome.Conflict);
        var supplier = result.Supplier;
        return supplier is null ? new(SupplierCollectionUpdateOutcome.Forbidden) : new(SupplierCollectionUpdateOutcome.Updated, new(
            supplier.CollectionAddress!, supplier.CollectionDistrict!, supplier.CollectionInstructions,
            supplier.CollectionDetailsAttestedAtUtc!.Value.UtcDateTime, supplier.RowVersion));
    }
}
