using Ecommerce_Backend.Application.DTOs.Bidding;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;

namespace Ecommerce_Backend.Application.Services.Interfaces.Bidding;

public enum BiddingRequestOutcome { Success, Missing, Invalid, Conflict }

public sealed record BiddingRequestResult(BiddingRequestOutcome Outcome, BiddingRequestResponse? Request = null,
    string? Error = null);

public sealed record BiddingComparisonResult(BiddingRequestOutcome Outcome, BiddingComparisonResponse? Comparison = null);
public sealed record BiddingRankingResult(BiddingRequestOutcome Outcome, BiddingRankingResponse? Ranking = null);
public sealed record BiddingAwardEligibilityResult(BiddingRequestOutcome Outcome, BiddingAwardEligibilityResponse? Eligibility = null);
public sealed record BiddingSplitBasketResult(BiddingRequestOutcome Outcome, BiddingSplitBasketResponse? Recommendation = null);
public sealed record BiddingAwardResult(BiddingRequestOutcome Outcome, BiddingAwardResponse? Award = null, string? Error = null);
public sealed record BiddingExtensionResult(BiddingRequestOutcome Outcome, BiddingExtensionResponse? Extension = null,
    string? Error = null);

public interface IBiddingRequestService
{
    Task<BiddingAwardResult> AwardAsync(int buyerId, long id, ConfirmBiddingAward input, AuthenticatedJwtAccount account,
        CancellationToken cancellationToken);
    Task<BiddingAwardResponse?> GetAwardAsync(int buyerId, long id, CancellationToken cancellationToken);
    Task<BiddingGeneratedOrders?> GetAwardOrdersAsync(int buyerId, Guid userId, long id, CancellationToken cancellationToken);
    Task<int?> ResolveBuyerAsync(Guid userId, CancellationToken cancellationToken);
    Task<BiddingRequestPage> ListAsync(int buyerId, BiddingRequestQuery query, CancellationToken cancellationToken);
    Task<BiddingRequestResponse?> GetAsync(int buyerId, long id, CancellationToken cancellationToken);
    Task<BiddingLifecycleResponse?> GetLifecycleAsync(int buyerId, long id, CancellationToken cancellationToken);
    Task<BiddingTimelineResponse?> GetTimelineAsync(int? buyerId, long id, BiddingTimelineQuery query,
        CancellationToken cancellationToken);
    Task<BiddingExtensionResult> ExtendAsync(int buyerId, long id, ExtendBiddingRequest input,
        CancellationToken cancellationToken);
    Task<BiddingComparisonResult> CompareAsync(int buyerId, long id, BiddingComparisonQuery query,
        CancellationToken cancellationToken);
    Task<BiddingRankingResult> RankAsync(int buyerId, long id, BiddingRankingQuery query,
        CancellationToken cancellationToken);
    Task<BiddingAwardEligibilityResult> GetAwardEligibilityAsync(int buyerId, long id, BiddingAwardEligibilityQuery query,
        CancellationToken cancellationToken);
    Task<BiddingSplitBasketResult> GetSplitBasketRecommendationAsync(int buyerId, long id, BiddingRankingPreferences preferences,
        CancellationToken cancellationToken);
    Task<BiddingRequestResult> CreateAsync(int buyerId, SaveBiddingDraft input, CancellationToken cancellationToken);
    Task<BiddingRequestResult> EditAsync(int buyerId, long id, SaveBiddingDraft input, CancellationToken cancellationToken);
    Task<BiddingRequestResult> DeleteAsync(int buyerId, long id, byte[] rowVersion, CancellationToken cancellationToken);
    Task<BiddingRequestResult> PublishAsync(int buyerId, long id, Guid operationId, byte[] rowVersion, CancellationToken cancellationToken);
    Task<BiddingRequestResult> CancelAsync(int buyerId, long id, Guid operationId, byte[] rowVersion, string reason,
        CancellationToken cancellationToken);
}
