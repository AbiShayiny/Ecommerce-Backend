using Ecommerce_Backend.Domain.Enums.Product;

namespace Ecommerce_Backend.Domain.Entities.Product
{
    public sealed class ProductImage
    {
        public const int MaximumRejectionReasonLength = 1000;

        public ProductImage(string storageKey)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(storageKey);
            StorageKey = storageKey;
        }

        public int Id { get; private set; }
        public int ProductId { get; private set; }
        public string StorageKey { get; private set; }
        public bool IsPrimary { get; private set; }
        public int DisplayOrder { get; private set; }
        public ProductImageModerationStatus ModerationStatus { get; private set; } = ProductImageModerationStatus.Pending;
        public string? RejectionReason { get; private set; }
        public Product Product { get; private set; } = null!;

        internal void AttachTo(Product product, int displayOrder)
        {
            Product = product;
            ProductId = product.Id;
            DisplayOrder = displayOrder;
        }

        internal void SetPrimary(bool isPrimary) => IsPrimary = isPrimary;

        internal void SetDisplayOrder(int displayOrder) => DisplayOrder = displayOrder;

        internal void Approve()
        {
            if (ModerationStatus is ProductImageModerationStatus.Pending or ProductImageModerationStatus.Rejected)
            {
                ModerationStatus = ProductImageModerationStatus.Approved;
            }

            if (RejectionReason is not null)
            {
                RejectionReason = null;
            }
        }

        internal void Reject(string normalizedReason)
        {
            ModerationStatus = ProductImageModerationStatus.Rejected;
            RejectionReason = normalizedReason;
        }
    }
}
