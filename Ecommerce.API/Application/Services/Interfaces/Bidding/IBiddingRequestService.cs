using Ecommerce_Backend.Application.DTOs.Bidding;

namespace Ecommerce_Backend.Application.Services.Interfaces.Bidding;

public enum BiddingRequestOutcome { Success, Missing, Invalid, Conflict }

public sealed record BiddingRequestResult(BiddingRequestOutcome Outcome, BiddingRequestResponse? Request = null,
    string? Error = null);

public interface IBiddingRequestService
{
    Task<int?> ResolveBuyerAsync(Guid userId, CancellationToken cancellationToken);
    Task<BiddingRequestPage> ListAsync(int buyerId, BiddingRequestQuery query, CancellationToken cancellationToken);
    Task<BiddingRequestResponse?> GetAsync(int buyerId, long id, CancellationToken cancellationToken);
    Task<BiddingRequestResult> CreateAsync(int buyerId, SaveBiddingDraft input, CancellationToken cancellationToken);
    Task<BiddingRequestResult> EditAsync(int buyerId, long id, SaveBiddingDraft input, CancellationToken cancellationToken);
    Task<BiddingRequestResult> DeleteAsync(int buyerId, long id, byte[] rowVersion, CancellationToken cancellationToken);
    Task<BiddingRequestResult> PublishAsync(int buyerId, long id, byte[] rowVersion, CancellationToken cancellationToken);
    Task<BiddingRequestResult> CancelAsync(int buyerId, long id, byte[] rowVersion, string reason,
        CancellationToken cancellationToken);
    Task<BiddingRequestExtensionResult> ExtendAsync(
        int buyerId, long id, ExtendBiddingRequest input, CancellationToken cancellationToken);
}
