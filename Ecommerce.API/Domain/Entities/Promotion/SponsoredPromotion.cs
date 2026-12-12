using Ecommerce_Backend.Domain.Enums.Promotion;

namespace Ecommerce_Backend.Domain.Entities.Promotion;

public sealed class SponsoredPromotion
{
    public Guid Id { get; set; }
    public int SupplierId { get; set; }
    public int ProductId { get; set; }
    public required string PlanId { get; set; }
    public required string PlanName { get; set; }
    public int DurationDays { get; set; }
    public decimal Price { get; set; }
    public SponsoredPaymentStatus PaymentStatus { get; set; }
    public SponsoredPromotionStatus Status { get; set; }
    public string? PaymentMethod { get; set; }
    public string? PaymentReference { get; set; }
    public string? PaymentReceiptName { get; set; }
    public DateTimeOffset RequestedAtUtc { get; set; }
    public DateTimeOffset? PaymentVerifiedAtUtc { get; set; }
    public DateTimeOffset? StartAtUtc { get; set; }
    public DateTimeOffset? EndAtUtc { get; set; }
    public Guid? ReviewedByUserId { get; set; }
    public DateTimeOffset? ReviewedAtUtc { get; set; }
    public string? RejectionReason { get; set; }
}
