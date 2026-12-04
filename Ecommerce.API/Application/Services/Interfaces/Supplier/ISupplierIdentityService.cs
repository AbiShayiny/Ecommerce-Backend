using System.Security.Claims;
using Ecommerce_Backend.Application.DTOs.Supplier;

namespace Ecommerce_Backend.Application.Services.Interfaces.Supplier;

public interface ISupplierIdentityService
{
    Task<SupplierIdentityResult> ResolveAsync(ClaimsPrincipal principal, CancellationToken cancellationToken);
}
