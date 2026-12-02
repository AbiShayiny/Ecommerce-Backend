using Ecommerce_Backend.Application.DTOs.Product;
using Ecommerce_Backend.Domain.Enums.Product;
using ProductEntity = Ecommerce_Backend.Domain.Entities.Product.Product;

namespace Ecommerce_Backend.Application.Services.Implementations.Product
{
    public static class SupplierProductDetailMapper
    {
        public static SupplierProductDetailResponse Map(ProductEntity product)
        {
            ArgumentNullException.ThrowIfNull(product);

            return new SupplierProductDetailResponse
            {
                Id = product.Id,
                SupplierId = product.SupplierId,
                CategoryId = product.CategoryId,
                Name = product.Name,
                Description = product.Description,
                Price = product.Price,
                StockQuantity = product.StockQuantity,
                WarrantyDurationMonths = product.WarrantyDurationMonths,
                Status = product.Status,
                ModerationStatus = product.ModerationStatus,
                SuspensionReason = product.ModerationStatus == ProductModerationStatus.Suspended
                    ? product.SuspensionReason
                    : null,
                CreatedAt = product.CreatedAt,
                UpdatedAt = product.UpdatedAt,
                Specifications = product.Specifications.Select(ProductSpecificationMapper.ToDto).ToArray(),
                Images = ProductImageMapper.MapSupplierImages(product)
            };
        }
    }
}
