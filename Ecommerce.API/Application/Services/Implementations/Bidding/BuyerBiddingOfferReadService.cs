using Ecommerce_Backend.Application.DTOs.Bidding;
using Ecommerce_Backend.Application.Repositories.Interfaces.Bidding;
using Ecommerce_Backend.Application.Services.Interfaces.Bidding;

namespace Ecommerce_Backend.Application.Services.Implementations.Bidding;

public sealed class BuyerBiddingOfferReadService(IBuyerBiddingOfferReadRepository repository)
    : IBuyerBiddingOfferReadService
{
    public Task<BuyerOfferReadResult> ListAsync(
        Guid applicationUserId, long biddingRequestId, BuyerBiddingOffersQuery query,
        CancellationToken cancellationToken) =>
        repository.ListAsync(applicationUserId, biddingRequestId, query, cancellationToken);

    public Task<BuyerOfferReadResult> GetAsync(
        Guid applicationUserId, long biddingRequestId, long offerId,
        CancellationToken cancellationToken) =>
        repository.GetAsync(applicationUserId, biddingRequestId, offerId, cancellationToken);

    public Task<BuyerOfferReadResult> CompareAsync(
        Guid applicationUserId, long biddingRequestId, CancellationToken cancellationToken) =>
        repository.CompareAsync(applicationUserId, biddingRequestId, cancellationToken);
}
