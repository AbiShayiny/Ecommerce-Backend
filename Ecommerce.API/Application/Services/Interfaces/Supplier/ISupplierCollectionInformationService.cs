using Ecommerce_Backend.Application.DTOs.Supplier;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;

namespace Ecommerce_Backend.Application.Services.Interfaces.Supplier;

public interface ISupplierCollectionInformationService
{
    Task<SupplierCollectionInformationResponse?> GetAsync(
        AuthenticatedJwtAccount account, CancellationToken cancellationToken);
    Task<SupplierCollectionUpdateResult> ReplaceAsync(
        AuthenticatedJwtAccount account, SupplierCollectionInformationRequest request, byte[] expectedRowVersion,
        CancellationToken cancellationToken);
}

public enum SupplierCollectionUpdateOutcome { Updated, Forbidden, Conflict }
public sealed record SupplierCollectionUpdateResult(SupplierCollectionUpdateOutcome Outcome,
    SupplierCollectionInformationResponse? Response = null);
