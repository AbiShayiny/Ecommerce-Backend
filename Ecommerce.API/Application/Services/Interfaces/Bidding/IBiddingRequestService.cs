using Ecommerce_Backend.Application.DTOs.Bidding;

namespace Ecommerce_Backend.Application.Services.Interfaces.Bidding;

public enum BiddingRequestOutcome { Success, Missing, Invalid, Conflict }

public sealed record BiddingRequestResult(BiddingRequestOutcome Outcome, BiddingRequestResponse? Request = null,
    string? Error = null);
public sealed record BiddingRequestOperationStatus(string State, string OperationType, long? ResourceId,
    int? HttpStatusCode, object? Result);

public interface IBiddingRequestService
{
    Task<int?> ResolveBuyerAsync(Guid userId, CancellationToken cancellationToken);
    Task<BiddingRequestPage> ListAsync(int buyerId, BiddingRequestQuery query, CancellationToken cancellationToken);
    Task<BiddingRequestResponse?> GetAsync(int buyerId, long id, CancellationToken cancellationToken);
    Task<BiddingRequestResult> CreateAsync(int buyerId, SaveBiddingDraft input, CancellationToken cancellationToken, Guid? idempotencyKey = null);
    Task<BiddingRequestOperationStatus> GetCreateOperationAsync(int buyerId, Guid idempotencyKey, CancellationToken cancellationToken);
    Task<BiddingRequestOperationStatus> GetOperationAsync(int buyerId, Guid idempotencyKey, CancellationToken cancellationToken);
    Task<BiddingRequestResult> EditAsync(int buyerId, long id, SaveBiddingDraft input, CancellationToken cancellationToken, Guid? idempotencyKey = null);
    Task<BiddingRequestResult> DeleteAsync(int buyerId, long id, byte[] rowVersion, CancellationToken cancellationToken, Guid? idempotencyKey = null);
    Task<BiddingRequestResult> PublishAsync(int buyerId, long id, byte[] rowVersion, CancellationToken cancellationToken, Guid? idempotencyKey = null);
    Task<BiddingRequestResult> CancelAsync(int buyerId, long id, byte[] rowVersion, string reason,
        CancellationToken cancellationToken, Guid? idempotencyKey = null);
    Task<BiddingRequestExtensionResult> ExtendAsync(
        int buyerId, long id, ExtendBiddingRequest input, CancellationToken cancellationToken, Guid? idempotencyKey = null);
}
