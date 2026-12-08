using Ecommerce_Backend.Application.DTOs.Bidding;

namespace Ecommerce_Backend.Application.Repositories.Interfaces.Bidding;

public interface IBuyerBiddingOfferReadRepository
{
    Task<BuyerOfferReadResult> ListAsync(
        Guid applicationUserId, long biddingRequestId, BuyerBiddingOffersQuery query,
        CancellationToken cancellationToken);

    Task<BuyerOfferReadResult> GetAsync(
        Guid applicationUserId, long biddingRequestId, long offerId,
        CancellationToken cancellationToken);

    Task<BuyerOfferReadResult> CompareAsync(
        Guid applicationUserId, long biddingRequestId, CancellationToken cancellationToken);
}
