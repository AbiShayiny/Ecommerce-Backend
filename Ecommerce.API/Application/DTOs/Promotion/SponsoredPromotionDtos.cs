using Ecommerce_Backend.Domain.Enums.Promotion;

namespace Ecommerce_Backend.Application.DTOs.Promotion;

public sealed record PromotionPlanResponse(string Id, string Name, int DurationDays, decimal Price, string Description, string? BadgeText);
public sealed record SponsoredPromotionResponse(
    Guid Id, int ProductId, int SupplierId, string SupplierName, string PlanId, string PlanName,
    int DurationDays, decimal Price, SponsoredPaymentStatus PaymentStatus, SponsoredPromotionStatus Status,
    string? PaymentMethod, string? PaymentReference, string? PaymentReceiptName,
    DateTimeOffset RequestedAtUtc, DateTimeOffset? PaymentVerifiedAtUtc, DateTimeOffset? StartAtUtc,
    DateTimeOffset? EndAtUtc, string? RejectionReason);
public sealed record PublicSponsoredProductResponse(
    Guid PromotionId, int ProductId, string Name, string? Brand, string Category, decimal Price,
    bool IsInStock, int WarrantyDurationMonths, string SupplierName, string? ImageUrl,
    DateTimeOffset StartAtUtc, DateTimeOffset EndAtUtc);
public sealed record CreateSponsoredPromotionRequest(string ProductPlanId);
public sealed record SubmitSponsoredPaymentRequest(string PaymentMethod, string PaymentReference, string? PaymentReceiptName);
public sealed record RejectSponsoredPromotionRequest(string Reason);
