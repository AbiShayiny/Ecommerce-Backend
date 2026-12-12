using Ecommerce_Backend.Application.DTOs.Promotion;

namespace Ecommerce_Backend.Application.Services.Interfaces.Promotion;

public interface ISponsoredPromotionService
{
    IReadOnlyList<PromotionPlanResponse> Plans { get; }
    Task<IReadOnlyList<PublicSponsoredProductResponse>> ListPublicAsync(CancellationToken cancellationToken);
    Task<IReadOnlyList<SponsoredPromotionResponse>> ListSupplierAsync(Guid userId, CancellationToken cancellationToken);
    Task<IReadOnlyList<SponsoredPromotionResponse>> ListAdminAsync(CancellationToken cancellationToken);
    Task<SponsoredPromotionResponse?> CreateAsync(Guid userId, int productId, string planId, CancellationToken cancellationToken);
    Task<SponsoredPromotionResponse?> SubmitPaymentAsync(Guid userId, Guid promotionId, SubmitSponsoredPaymentRequest request, CancellationToken cancellationToken);
    Task<SponsoredPromotionResponse?> VerifyPaymentAsync(Guid promotionId, CancellationToken cancellationToken);
    Task<SponsoredPromotionResponse?> ApproveAsync(Guid adminUserId, Guid promotionId, CancellationToken cancellationToken);
    Task<SponsoredPromotionResponse?> RejectAsync(Guid adminUserId, Guid promotionId, string reason, CancellationToken cancellationToken);
}
