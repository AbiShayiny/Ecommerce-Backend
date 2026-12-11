using Ecommerce_Backend.Application.DTOs.Product;
using Ecommerce_Backend.Domain.Enums.Product;
using CategoryEntity = Ecommerce_Backend.Domain.Entities.Category.Category;
using ProductEntity = Ecommerce_Backend.Domain.Entities.Product.Product;
using SupplierEntity = Ecommerce_Backend.Domain.Entities.Supplier.Supplier;

namespace Ecommerce_Backend.Application.Services.Implementations.Product
{
    public static class PublicProductDetailMapper
    {
        public static IQueryable<ProductDetailResponse> Project(
            IQueryable<ProductEntity> products, IQueryable<SupplierEntity> suppliers, IQueryable<CategoryEntity> categories) =>
            from product in products
            join supplier in suppliers on product.SupplierId equals supplier.Id
            join category in categories on product.CategoryId equals category.Id
            let approvedImages = product.Images.Where(image => image.ModerationStatus == ProductImageModerationStatus.Approved)
            let coverId = approvedImages.OrderByDescending(image => image.IsPrimary)
                .ThenBy(image => image.DisplayOrder).ThenBy(image => image.Id)
                .Select(image => (int?)image.Id).FirstOrDefault()
            select new ProductDetailResponse
            {
                Id = product.Id,
                Name = product.Name,
                Description = product.Description,
                CategoryId = product.CategoryId,
                Category = new ProductCategorySummary(category.Id, category.Code, category.Name),
                Price = product.Price,
                IsInStock = product.StockQuantity > 0,
                WarrantyDurationMonths = product.WarrantyDurationMonths,
                CreatedAt = DateTime.SpecifyKind(product.CreatedAt, DateTimeKind.Utc),
                Supplier = new PublicProductSupplierSummary(supplier.BusinessName),
                Specifications = product.Specifications.OrderBy(specification => specification.Id)
                    .Select(specification => new ProductSpecificationDto { Key = specification.Key, Value = specification.Value })
                    .ToArray(),
                Images = approvedImages.OrderBy(image => image.DisplayOrder).ThenBy(image => image.Id)
                    .Select(image => new PublicProductImageResponse
                    {
                        Id = image.Id,
                        DisplayOrder = image.DisplayOrder,
                        IsCoverImage = image.Id == coverId
                    }).ToArray()
            };

        public static ProductDetailResponse AddPublicImageUrls(ProductDetailResponse product)
        {
            ArgumentNullException.ThrowIfNull(product);

            return new ProductDetailResponse
            {
                Id = product.Id,
                Name = product.Name,
                Description = product.Description,
                CategoryId = product.CategoryId,
                Category = product.Category,
                Price = product.Price,
                IsInStock = product.IsInStock,
                WarrantyDurationMonths = product.WarrantyDurationMonths,
                CreatedAt = product.CreatedAt,
                Supplier = product.Supplier,
                Specifications = product.Specifications,
                Images = product.Images.Select(image => new PublicProductImageResponse
                {
                    Id = image.Id,
                    ImageUrl = ProductImageMapper.GetPublicImageUrl(product.Id, image.Id),
                    DisplayOrder = image.DisplayOrder,
                    IsCoverImage = image.IsCoverImage
                }).ToArray()
            };
        }
    }
}
