using Ecommerce_Backend.Application.DTOs.Product;
using Ecommerce_Backend.Domain.Entities.Product;
using Ecommerce_Backend.Domain.Enums.Product;
using ProductEntity = Ecommerce_Backend.Domain.Entities.Product.Product;

namespace Ecommerce_Backend.Application.Services.Implementations.Product
{
    public static class ProductImageMapper
    {
        public static IReadOnlyList<PublicProductImageResponse> MapPublicImages(ProductEntity product)
        {
            ArgumentNullException.ThrowIfNull(product);

            var approvedImages = product.GetApprovedImages();
            var cover = product.GetPublicCoverImage();

            return approvedImages.Select(image => new PublicProductImageResponse
            {
                Id = image.Id,
                ImageUrl = $"/api/products/{product.Id}/images/{image.Id}",
                DisplayOrder = image.DisplayOrder,
                IsCoverImage = ReferenceEquals(image, cover)
            }).ToArray();
        }

        public static IReadOnlyList<SupplierProductImageResponse> MapSupplierImages(ProductEntity product)
        {
            ArgumentNullException.ThrowIfNull(product);

            return product.Images
                .OrderBy(image => image.DisplayOrder)
                .ThenBy(image => image.Id)
                .Select(image => new SupplierProductImageResponse
                {
                    Id = image.Id,
                    ImageUrl = $"/api/supplier/products/{product.Id}/images/{image.Id}",
                    DisplayOrder = image.DisplayOrder,
                    IsPrimary = image.IsPrimary,
                    ModerationStatus = image.ModerationStatus,
                    RejectionReason = image.ModerationStatus == ProductImageModerationStatus.Rejected
                        ? image.RejectionReason
                        : null
                })
                .ToArray();
        }

        public static SupplierProductImageResponse MapSupplierImage(int productId, ProductImage image) => new()
        {
            Id = image.Id,
            ImageUrl = $"/api/supplier/products/{productId}/images/{image.Id}",
            DisplayOrder = image.DisplayOrder,
            IsPrimary = image.IsPrimary,
            ModerationStatus = image.ModerationStatus,
            RejectionReason = image.ModerationStatus == ProductImageModerationStatus.Rejected
                ? image.RejectionReason
                : null
        };
    }
}
