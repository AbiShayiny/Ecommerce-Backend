using Ecommerce_Backend.Application.DTOs.Review;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Domain.Enums.Review;

namespace Ecommerce_Backend.Application.Services.Interfaces.Review;

public enum ReviewMutationStatus { Updated, Created, Deleted, Forbidden, NotFound, Conflict }
public sealed record ReviewMutationResult(ReviewMutationStatus Status, ReviewResponse? Review = null);

public enum ReviewModerationStatusResult { Updated, NotFound, Conflict }
public sealed record ReviewModerationResult(ReviewModerationStatusResult Status, AdminReviewResponse? Review = null);

public interface IReviewService
{
    Task<ReviewMutationResult> CreateAsync(Guid orderId, int productId, AuthenticatedJwtAccount account,
        ReviewWriteRequest request, CancellationToken cancellationToken);
    Task<ReviewMutationResult> UpdateAsync(int reviewId, AuthenticatedJwtAccount account,
        ReviewWriteRequest request, string? expectedETag, CancellationToken cancellationToken);
    Task<ReviewMutationResult> DeleteAsync(int reviewId, AuthenticatedJwtAccount account,
        string? expectedETag, CancellationToken cancellationToken);
    Task<BuyerReviewsPageResponse?> ListMineAsync(AuthenticatedJwtAccount account, int page, int pageSize,
        CancellationToken cancellationToken);
    Task<PublicReviewsPageResponse?> ListPublicAsync(int productId, int page, int pageSize,
        CancellationToken cancellationToken);
    Task<AdminReviewsPageResponse> ListAdminAsync(AdminReviewListQuery query, CancellationToken cancellationToken);
    Task<AdminReviewResponse?> GetAdminAsync(int reviewId, CancellationToken cancellationToken);
    Task<ReviewModerationResult> ModerateAsync(int reviewId, Guid adminUserId,
        ReviewModerationStatus status, string? reason, string? expectedETag, CancellationToken cancellationToken);
    Task<IReadOnlyList<ReviewModerationHistoryResponse>> GetHistoryAsync(int reviewId, CancellationToken cancellationToken);
}
