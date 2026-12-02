using ProductEntity = Ecommerce_Backend.Domain.Entities.Product.Product;

namespace Ecommerce_Backend.Application.Repositories.Interfaces.Product;

public interface IProductCheckoutInventory
{
    // Both operations participate in the caller's checkout transaction.
    Task<ProductEntity?> LockForCheckoutAsync(int productId, CancellationToken cancellationToken);
    Task<bool> TryConsumeCheckoutStockAsync(int productId, int quantity, CancellationToken cancellationToken);
}
