using Ecommerce_Backend.Domain.Enums.Product;

namespace Ecommerce_Backend.Domain.Entities.Product
{
    public sealed class Product
    {
        private const int MaximumImageCount = 5;
        private readonly List<ProductImage> _images = new();

        public int Id { get; set; }
        public int SupplierId { get; set; }
        public int CategoryId { get; set; }
        public required string Name { get; set; }
        public string? Brand { get; set; }
        public required string Description { get; set; }
        public decimal Price { get; set; }
        public int StockQuantity { get; set; }
        public int WarrantyDurationMonths { get; set; }
        public ProductStatus Status { get; private set; } = ProductStatus.Draft;
        public ProductModerationStatus ModerationStatus { get; private set; } = ProductModerationStatus.Active;
        public string? SuspensionReason { get; private set; }
        public DateTime? SuspendedAt { get; private set; }
        public DateTime CreatedAt { get; set; }
        public DateTime? UpdatedAt { get; set; }
        public ICollection<ProductSpecification> Specifications { get; set; } = new List<ProductSpecification>();
        public IReadOnlyList<ProductImage> Images => _images.AsReadOnly();

        public bool TryPublish()
        {
            if (Status != ProductStatus.Draft
                || ModerationStatus != ProductModerationStatus.Active
                || !Images.Any(image => image.ModerationStatus == ProductImageModerationStatus.Approved))
            {
                return false;
            }

            Status = ProductStatus.Published;
            return true;
        }

        public bool TryDeactivate()
        {
            if (Status != ProductStatus.Published)
            {
                return false;
            }

            Status = ProductStatus.Deactivated;
            return true;
        }

        public bool TryReactivate()
        {
            if (Status != ProductStatus.Deactivated)
            {
                return false;
            }

            Status = ProductStatus.Draft;
            return true;
        }

        public bool TrySuspend(string? reason, DateTime suspendedAtUtc)
        {
            if (ModerationStatus != ProductModerationStatus.Active
                || string.IsNullOrWhiteSpace(reason)
                || suspendedAtUtc.Kind != DateTimeKind.Utc)
            {
                return false;
            }

            var normalizedReason = reason.Trim();
            ModerationStatus = ProductModerationStatus.Suspended;
            SuspensionReason = normalizedReason;
            SuspendedAt = suspendedAtUtc;
            return true;
        }

        public bool TryReinstate()
        {
            if (ModerationStatus != ProductModerationStatus.Suspended)
            {
                return false;
            }

            ModerationStatus = ProductModerationStatus.Active;
            SuspensionReason = null;
            SuspendedAt = null;
            return true;
        }

        public bool CanAddImage() => _images.Count < MaximumImageCount;

        public bool TryAddImage(ProductImage? image)
        {
            if (image is null || !CanAddImage() || image.Product is not null
                || image.ProductId != 0 || image.Id != 0 || _images.Contains(image)
                || image.ModerationStatus != ProductImageModerationStatus.Pending || image.IsPrimary)
            {
                return false;
            }

            var lastOrder = _images.Count == 0 ? -1 : _images.Max(existing => existing.DisplayOrder);
            if (lastOrder == int.MaxValue)
            {
                return false;
            }

            image.AttachTo(this, lastOrder + 1);
            _images.Add(image);
            return true;
        }

        public bool TryRemoveImage(int imageId, out ProductImage? removedImage)
        {
            removedImage = null;
            if (!CanRemoveImage(imageId))
            {
                return false;
            }

            var image = _images.First(candidate => candidate.Id == imageId);
            if (!ReferenceEquals(image.Product, this) || image.ProductId != Id)
            {
                return false;
            }

            _images.Remove(image);
            var remaining = _images.OrderBy(candidate => candidate.DisplayOrder)
                .ThenBy(candidate => candidate.Id)
                .ToArray();
            for (var index = 0; index < remaining.Length; index++)
            {
                if (remaining[index].DisplayOrder != index)
                {
                    remaining[index].SetDisplayOrder(index);
                }
            }

            removedImage = image;
            return true;
        }

        public IReadOnlyList<ProductImage> GetApprovedImages() => Images
            .Where(image => image.ModerationStatus == ProductImageModerationStatus.Approved)
            .OrderBy(image => image.DisplayOrder)
            .ThenBy(image => image.Id)
            .ToArray();

        public ProductImage? GetPublicCoverImage()
        {
            var approvedImages = GetApprovedImages();
            return approvedImages.FirstOrDefault(image => image.IsPrimary) ?? approvedImages.FirstOrDefault();
        }

        public bool TrySetPrimaryImage(int imageId)
        {
            var selected = Images.FirstOrDefault(image => image.Id == imageId);
            if (selected is null || selected.ModerationStatus is not
                (ProductImageModerationStatus.Pending or ProductImageModerationStatus.Approved))
            {
                return false;
            }

            foreach (var image in Images)
            {
                var isPrimary = ReferenceEquals(image, selected);
                if (image.IsPrimary != isPrimary)
                {
                    image.SetPrimary(isPrimary);
                }
            }

            return true;
        }

        public bool TryReorderImages(IReadOnlyList<int>? imageIds)
        {
            if (imageIds is null || imageIds.Count > MaximumImageCount || imageIds.Count != Images.Count)
            {
                return false;
            }

            if (imageIds.Count == 0)
            {
                return true;
            }

            var imagesById = new Dictionary<int, ProductImage>();
            foreach (var image in Images)
            {
                if (!imagesById.TryAdd(image.Id, image))
                {
                    return false;
                }
            }

            var orderedImages = new ProductImage[imageIds.Count];
            for (var index = 0; index < orderedImages.Length; index++)
            {
                var imageId = imageIds[index];
                if (imageId <= 0 || !imagesById.Remove(imageId, out var image))
                {
                    return false;
                }

                orderedImages[index] = image;
            }

            for (var index = 0; index < orderedImages.Length; index++)
            {
                var image = orderedImages[index];
                if (image.DisplayOrder != index)
                {
                    image.SetDisplayOrder(index);
                }
            }

            return true;
        }

        public bool CanRemoveImage(int imageId)
        {
            if (imageId <= 0 || ModerationStatus == ProductModerationStatus.Suspended)
            {
                return false;
            }

            var selected = Images.FirstOrDefault(image => image.Id == imageId);
            if (selected is null)
            {
                return false;
            }

            return Status != ProductStatus.Published
                || selected.ModerationStatus != ProductImageModerationStatus.Approved
                || Images.Any(image => image.Id != imageId
                    && image.ModerationStatus == ProductImageModerationStatus.Approved);
        }

        public bool TryApproveImage(int imageId)
        {
            if (imageId <= 0)
            {
                return false;
            }

            var image = Images.FirstOrDefault(candidate => candidate.Id == imageId);
            if (image is null || image.ModerationStatus is not
                (ProductImageModerationStatus.Pending or ProductImageModerationStatus.Approved or
                 ProductImageModerationStatus.Rejected))
            {
                return false;
            }

            image.Approve();

            return true;
        }

        public bool TryRejectImage(int imageId, string? reason)
        {
            if (imageId <= 0 || string.IsNullOrWhiteSpace(reason))
            {
                return false;
            }

            var image = Images.FirstOrDefault(candidate => candidate.Id == imageId);
            if (image is null)
            {
                return false;
            }

            var normalizedReason = reason.Trim();
            if (normalizedReason.Length > ProductImage.MaximumRejectionReasonLength)
            {
                return false;
            }

            if (image.ModerationStatus == ProductImageModerationStatus.Rejected &&
                !string.Equals(image.RejectionReason?.Trim(), normalizedReason, StringComparison.Ordinal))
            {
                return false;
            }

            if (image.ModerationStatus is not
                (ProductImageModerationStatus.Pending or ProductImageModerationStatus.Approved or
                 ProductImageModerationStatus.Rejected))
            {
                return false;
            }

            if (image.ModerationStatus == ProductImageModerationStatus.Approved &&
                Status == ProductStatus.Published &&
                !Images.Any(candidate => candidate.Id != imageId &&
                    candidate.ModerationStatus == ProductImageModerationStatus.Approved))
            {
                return false;
            }

            if (image.ModerationStatus != ProductImageModerationStatus.Rejected)
            {
                image.Reject(normalizedReason);
            }

            if (image.IsPrimary)
            {
                image.SetPrimary(false);
            }

            return true;
        }
    }
}
