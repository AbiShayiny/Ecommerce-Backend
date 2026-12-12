using Ecommerce_Backend.Application.DTOs.Buyer;

namespace Ecommerce_Backend.Application.Services.Interfaces.Buyer;

public interface ISavedProductService
{
    Task<IReadOnlyList<SavedProductResponse>> ListAsync(Guid userId, CancellationToken cancellationToken);
    Task<SavedProductResponse?> SaveAsync(Guid userId, int productId, CancellationToken cancellationToken);
    Task<bool> RemoveAsync(Guid userId, int productId, CancellationToken cancellationToken);
}
