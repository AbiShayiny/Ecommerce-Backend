using Ecommerce_Backend.Application.DTOs.Supplier;

namespace Ecommerce_Backend.Application.Services.Interfaces.Supplier;

public interface ISupplierRegistrationService
{
    Task<SupplierRegistrationResult> RegisterAsync(RegisterSupplierRequest request, CancellationToken cancellationToken);
}
