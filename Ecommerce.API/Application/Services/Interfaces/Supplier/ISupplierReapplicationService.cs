using Ecommerce_Backend.Application.DTOs.Supplier;

namespace Ecommerce_Backend.Application.Services.Interfaces.Supplier;

public interface ISupplierReapplicationService
{
    Task<SupplierReapplicationResult> ReapplyAsync(
        ReapplySupplierRequest request,
        CancellationToken cancellationToken);
}
