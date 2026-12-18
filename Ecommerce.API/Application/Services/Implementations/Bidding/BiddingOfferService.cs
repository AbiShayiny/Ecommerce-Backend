using Ecommerce_Backend.Application.DTOs.Bidding;
using Ecommerce_Backend.Application.Repositories.Interfaces.Bidding;
using Ecommerce_Backend.Application.Services.Interfaces.Bidding;
using Ecommerce_Backend.Domain.Entities.Bidding;

namespace Ecommerce_Backend.Application.Services.Implementations.Bidding;

public sealed class BiddingOfferService(
    IBiddingOfferRepository repository, IConfiguration configuration) : IBiddingOfferService
{
    public Task<BiddingOfferSubmissionResult> SubmitAsync(
        Guid applicationUserId, long biddingRequestId,
        SubmitBiddingOfferRequest request, CancellationToken cancellationToken, Guid? idempotencyKey = null)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (applicationUserId == Guid.Empty || biddingRequestId <= 0 || request.Items is null ||
            request.Items.Length == 0 || request.Items.Length > BiddingRequest.ItemLimit)
        {
            return Task.FromResult(new BiddingOfferSubmissionResult(BiddingOfferSubmissionOutcome.InvalidOffer));
        }

        if (request.Items.Any(item => item is null || item.BiddingRequestItemId <= 0 ||
            item.UnitPrice <= 0 || item.UnitPrice > BiddingOffer.MaximumAmount ||
            decimal.Round(item.UnitPrice, 2) != item.UnitPrice) ||
            request.Items.Select(item => item.BiddingRequestItemId).Distinct().Count() != request.Items.Length)
        {
            return Task.FromResult(new BiddingOfferSubmissionResult(BiddingOfferSubmissionOutcome.InvalidOffer));
        }

        var currency = configuration["Checkout:Currency"] ?? string.Empty;

        var lines = request.Items
            .Select(item => new BiddingOfferSubmissionLine(item.BiddingRequestItemId, item.UnitPrice))
            .ToArray();
        return repository.SubmitAsync(applicationUserId, biddingRequestId, currency, lines, cancellationToken, idempotencyKey);
    }

    public Task<SupplierOfferOperationStatus> GetSubmitOperationAsync(Guid applicationUserId, Guid idempotencyKey,
        CancellationToken cancellationToken) => applicationUserId == Guid.Empty || idempotencyKey == Guid.Empty
        ? Task.FromResult(new SupplierOfferOperationStatus("unknown", "unknown", null, null, null, null))
        : repository.GetSubmitOperationAsync(applicationUserId, idempotencyKey, cancellationToken);

    public Task<SupplierBiddingOffersPage?> ListOwnAsync(
        Guid applicationUserId, SupplierBiddingOffersQuery query, CancellationToken cancellationToken)
    {
        if (applicationUserId == Guid.Empty || query is null || query.Page < 1 ||
            query.PageSize < 1 || query.PageSize > SupplierBiddingOffersQuery.MaximumPageSize)
            return Task.FromResult<SupplierBiddingOffersPage?>(null);
        return repository.ListOwnAsync(applicationUserId, query, cancellationToken);
    }

    public Task<SupplierBiddingOfferDetail?> GetOwnAsync(
        Guid applicationUserId, long offerId, CancellationToken cancellationToken) =>
        applicationUserId == Guid.Empty || offerId <= 0
            ? Task.FromResult<SupplierBiddingOfferDetail?>(null)
            : repository.GetOwnAsync(applicationUserId, offerId, cancellationToken);

    public Task<BiddingOfferMutationResult> UpdateOwnAsync(
        Guid applicationUserId, long offerId, UpdateBiddingOfferRequest request,
        CancellationToken cancellationToken)
    {
        if (applicationUserId == Guid.Empty || offerId <= 0 || request is null ||
            request.RowVersion is not { Length: 8 } || !IsValidLines(request.Items))
            return Task.FromResult(new BiddingOfferMutationResult(BiddingOfferMutationOutcome.InvalidOffer));
        var lines = request.Items.Select(item =>
            new BiddingOfferSubmissionLine(item.BiddingRequestItemId, item.UnitPrice)).ToArray();
        return repository.UpdateOwnAsync(applicationUserId, offerId, request.RowVersion, lines, cancellationToken);
    }

    public Task<BiddingOfferMutationResult> WithdrawOwnAsync(
        Guid applicationUserId, long offerId, WithdrawBiddingOfferRequest request,
        CancellationToken cancellationToken) =>
        applicationUserId == Guid.Empty || offerId <= 0 || request is null ||
        request.RowVersion is not { Length: 8 }
            ? Task.FromResult(new BiddingOfferMutationResult(BiddingOfferMutationOutcome.InvalidOffer))
            : repository.WithdrawOwnAsync(applicationUserId, offerId, request.RowVersion, cancellationToken);

    private static bool IsValidLines(SubmitBiddingOfferItemRequest[]? items) =>
        items is { Length: > 0 and <= BiddingRequest.ItemLimit } &&
        items.All(item => item is not null && item.BiddingRequestItemId > 0 &&
            item.UnitPrice > 0 && item.UnitPrice <= BiddingOffer.MaximumAmount &&
            decimal.Round(item.UnitPrice, 2) == item.UnitPrice) &&
        items.Select(item => item.BiddingRequestItemId).Distinct().Count() == items.Length;
}
