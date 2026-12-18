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
        var supplier = await suppliers.GetByApplicationUserIdAsync(account.UserId, cancellationToken);
        if (supplier is null || supplier.ApprovalStatus != Domain.Enums.Supplier.SupplierApprovalStatus.Approved ||
            supplier.CollectionAddress is null || supplier.CollectionDistrict is null ||
            supplier.CollectionDetailsAttestedAtUtc is null)
        {
            return null;
        }

        return new(
            supplier.CollectionAddress,
            supplier.CollectionDistrict,
            supplier.CollectionInstructions,
            supplier.CollectionDetailsAttestedAtUtc.Value.UtcDateTime);
    }

    public async Task<SupplierCollectionInformationResponse?> ReplaceAsync(
        AuthenticatedJwtAccount account, SupplierCollectionInformationRequest request,
        CancellationToken cancellationToken)
    {
        var supplier = await suppliers.ReplaceCollectionInformationAsync(
            account.UserId, account.TokenVersion, request.CollectionAddress!, request.CollectionDistrict!,
            request.CollectionInstructions, cancellationToken);

        return supplier is null ? null : new(
            supplier.CollectionAddress!, supplier.CollectionDistrict!, supplier.CollectionInstructions,
            supplier.CollectionDetailsAttestedAtUtc!.Value.UtcDateTime);
    }
}
