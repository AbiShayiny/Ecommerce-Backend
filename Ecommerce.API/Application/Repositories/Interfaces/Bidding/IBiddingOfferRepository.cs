using Ecommerce_Backend.Application.DTOs.Bidding;

namespace Ecommerce_Backend.Application.Repositories.Interfaces.Bidding;

public interface IBiddingOfferRepository
{
    Task<BiddingOfferSubmissionResult> SubmitAsync(
        Guid applicationUserId, long biddingRequestId, string currency,
        IReadOnlyCollection<BiddingOfferSubmissionLine> lines, CancellationToken cancellationToken,
        Guid? idempotencyKey = null);

    Task<SupplierOfferOperationStatus> GetSubmitOperationAsync(Guid applicationUserId, Guid idempotencyKey,
        CancellationToken cancellationToken);

    Task<SupplierBiddingOffersPage?> ListOwnAsync(
        Guid applicationUserId, SupplierBiddingOffersQuery query,
        CancellationToken cancellationToken);

    Task<SupplierBiddingOfferDetail?> GetOwnAsync(
        Guid applicationUserId, long offerId, CancellationToken cancellationToken);

    Task<BiddingOfferMutationResult> UpdateOwnAsync(
        Guid applicationUserId, long offerId, byte[] rowVersion,
        IReadOnlyCollection<BiddingOfferSubmissionLine> lines, CancellationToken cancellationToken);

    Task<BiddingOfferMutationResult> WithdrawOwnAsync(
        Guid applicationUserId, long offerId, byte[] rowVersion, CancellationToken cancellationToken);
}
