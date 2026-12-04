using Ecommerce_Backend.Application.DTOs.Supplier;

namespace Ecommerce_Backend.Application.Services.Interfaces.Supplier;

public interface ISupplierEligibilityService
{
    SupplierEligibilityResult Evaluate(
        SupplierIdentityResult identity,
        SupplierEligibilityOperation operation);
}
