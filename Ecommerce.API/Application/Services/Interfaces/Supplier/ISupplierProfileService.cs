using System.Security.Claims;
using Ecommerce_Backend.Application.DTOs.Supplier;

namespace Ecommerce_Backend.Application.Services.Interfaces.Supplier;

public interface ISupplierProfileService
{
    Task<SupplierProfileOperationResult> GetOwnProfileAsync(
        ClaimsPrincipal principal,
        CancellationToken cancellationToken);

    Task<SupplierProfileOperationResult> UpdateOwnProfileAsync(
        ClaimsPrincipal principal,
        UpdateSupplierProfileRequest request,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken);
}
