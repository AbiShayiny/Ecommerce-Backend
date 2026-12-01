using Ecommerce_Backend.Domain.Entities.Product;
using Ecommerce_Backend.Domain.Enums.Product;
using ProductEntity = Ecommerce_Backend.Domain.Entities.Product.Product;

namespace Ecommerce_Backend.Application.Repositories.Interfaces.Product;

public interface IProductModerationRepository
{
    /// <summary>
    /// Evaluates the decision under the Product row lock and persists the transition and returned
    /// audit together. A null audit leaves the Product unchanged. A null status means the Product is missing.
    /// </summary>
    Task<ProductModerationStatus?> ModerateAsync(
        int productId,
        Func<ProductEntity, ProductModerationAudit?> decide,
        CancellationToken cancellationToken);
}
