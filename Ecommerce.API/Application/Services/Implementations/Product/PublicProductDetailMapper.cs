using Ecommerce_Backend.Application.DTOs.Product;
using Ecommerce_Backend.Domain.Enums.Product;
using Ecommerce_Backend.Domain.Enums.Review;
using CategoryEntity = Ecommerce_Backend.Domain.Entities.Category.Category;
using ProductEntity = Ecommerce_Backend.Domain.Entities.Product.Product;
using SupplierEntity = Ecommerce_Backend.Domain.Entities.Supplier.Supplier;

namespace Ecommerce_Backend.Application.Services.Implementations.Product
{
    public static class PublicProductDetailMapper
    {
        public static IQueryable<ProductDetailResponse> Project(
            IQueryable<ProductEntity> products, IQueryable<SupplierEntity> suppliers, IQueryable<CategoryEntity> categories,
            IQueryable<Ecommerce_Backend.Domain.Entities.Review.Review> reviews) =>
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
                AverageRating = reviews.Where(review => review.ProductId == product.Id && review.ModerationStatus == ReviewModerationStatus.Approved)
                    .Select(review => (decimal?)review.Rating).Average(),
                ReviewCount = reviews.Count(review => review.ProductId == product.Id && review.ModerationStatus == ReviewModerationStatus.Approved),
                Supplier = new PublicProductSupplierSummary(supplier.BusinessName),
                Specifications = product.Specifications.OrderBy(specification => specification.Id)
                    .Select(specification => new ProductSpecificationDto { Key = specification.Key, Value = specification.Value })
                    .ToArray(),
                Images = approvedImages.OrderBy(image => image.DisplayOrder).ThenBy(image => image.Id)
                    .Select(image => new PublicProductImageResponse
                    {
                        Id = image.Id,
                        ImageUrl = $"/api/products/{product.Id}/images/{image.Id}",
                        DisplayOrder = image.DisplayOrder,
                        IsCoverImage = image.Id == coverId
                    }).ToArray()
            };
    }
}
