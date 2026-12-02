using Ecommerce_Backend.Application.DTOs.Product;
using Ecommerce_Backend.Domain.Enums.Product;
using ProductEntity = Ecommerce_Backend.Domain.Entities.Product.Product;

namespace Ecommerce_Backend.Application.Services.Implementations.Product
{
    public static class SupplierProductDetailMapper
    {
        public static SupplierProductDetailResponse Map(ProductEntity product, ProductCategorySummary? category = null)
        {
            ArgumentNullException.ThrowIfNull(product);

            return new SupplierProductDetailResponse
            {
                Id = product.Id,
                SupplierId = product.SupplierId,
                CategoryId = product.CategoryId,
                Category = category,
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
                CreatedAt = DateTime.SpecifyKind(product.CreatedAt, DateTimeKind.Utc),
                UpdatedAt = product.UpdatedAt is { } updatedAt
                    ? DateTime.SpecifyKind(updatedAt, DateTimeKind.Utc)
                    : null,
                Specifications = product.Specifications.OrderBy(specification => specification.Id)
                    .Select(ProductSpecificationMapper.ToDto).ToArray(),
                Images = ProductImageMapper.MapSupplierImages(product)
            };
        }
    }
}
