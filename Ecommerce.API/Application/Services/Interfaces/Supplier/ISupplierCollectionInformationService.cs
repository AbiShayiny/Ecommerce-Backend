using Ecommerce_Backend.Application.DTOs.Supplier;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;

namespace Ecommerce_Backend.Application.Services.Interfaces.Supplier;

public interface ISupplierCollectionInformationService
{
    Task<SupplierCollectionInformationResponse?> ReplaceAsync(
        AuthenticatedJwtAccount account, SupplierCollectionInformationRequest request,
        CancellationToken cancellationToken);
}
