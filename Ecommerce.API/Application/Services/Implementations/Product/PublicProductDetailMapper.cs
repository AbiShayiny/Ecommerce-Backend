using Ecommerce_Backend.Application.DTOs.Product;
using ProductEntity = Ecommerce_Backend.Domain.Entities.Product.Product;

namespace Ecommerce_Backend.Application.Services.Implementations.Product
{
    public static class PublicProductDetailMapper
    {
        public static ProductDetailResponse Map(ProductEntity product)
        {
            ArgumentNullException.ThrowIfNull(product);

            return new ProductDetailResponse
            {
                Id = product.Id,
                Name = product.Name,
                Description = product.Description,
                CategoryId = product.CategoryId,
                Price = product.Price,
                IsInStock = product.StockQuantity > 0,
                WarrantyDurationMonths = product.WarrantyDurationMonths,
                CreatedAt = product.CreatedAt,
                Specifications = product.Specifications.Select(ProductSpecificationMapper.ToDto).ToArray(),
                Images = ProductImageMapper.MapPublicImages(product)
            };
        }
    }
}
