using Ecommerce_Backend.Domain.Enums.Supplier;

namespace Ecommerce_Backend.Application.Services.Interfaces.Auth;

public interface IJwtAccountStateStore
{
    Task<bool> IsActiveAsync(Guid userId, CancellationToken cancellationToken);
    Task<bool> HasExactlySupplierRoleAsync(Guid userId, CancellationToken cancellationToken);
    Task<SupplierApprovalStatus?> GetSupplierApprovalStatusAsync(
        Guid userId, CancellationToken cancellationToken);
}
