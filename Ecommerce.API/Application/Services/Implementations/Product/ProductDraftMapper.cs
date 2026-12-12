using Ecommerce_Backend.Application.DTOs.Product;
using ProductEntity = Ecommerce_Backend.Domain.Entities.Product.Product;

namespace Ecommerce_Backend.Application.Services.Implementations.Product
{
    public static class ProductDraftMapper
    {
        public static ProductEntity Map(
            CreateProductRequest request,
            int supplierId,
            DateTime createdAtUtc)
        {
            ArgumentNullException.ThrowIfNull(request);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(supplierId);

            if (createdAtUtc.Kind != DateTimeKind.Utc)
            {
                throw new ArgumentException("The creation timestamp must be UTC.", nameof(createdAtUtc));
            }

            return new ProductEntity
            {
                SupplierId = supplierId,
                Name = request.Name.Trim(),
                Brand = string.IsNullOrWhiteSpace(request.Brand) ? null : request.Brand.Trim(),
                Description = request.Description.Trim(),
                CategoryId = request.CategoryId,
                Price = request.Price,
                StockQuantity = request.StockQuantity,
                WarrantyDurationMonths = request.WarrantyDurationMonths,
                CreatedAt = createdAtUtc,
                Specifications = request.Specifications?.Select(ProductSpecificationMapper.Map).ToList() ?? []
            };
        }
    }
}
