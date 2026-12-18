using Ecommerce_Backend.Application.DTOs.Bidding;
using Ecommerce_Backend.Application.Repositories.Interfaces.Bidding;
using Ecommerce_Backend.Application.Services.Interfaces.Bidding;

namespace Ecommerce_Backend.Application.Services.Implementations.Bidding;

public sealed class BiddingAwardService(IBiddingAwardRepository repository) : IBiddingAwardService
{
    public Task<BiddingAwardResult> CreateAsync(Guid userId, long requestId,
        CreateBiddingAwardRequest input, CancellationToken cancellationToken, Guid? idempotencyKey = null) =>
        repository.CreateAsync(userId, requestId, input, cancellationToken, idempotencyKey);

    public Task<BiddingAwardOperationStatus> GetOperationAsync(Guid userId, Guid idempotencyKey,
        CancellationToken cancellationToken) => repository.GetOperationAsync(userId, idempotencyKey, cancellationToken);

    public Task<BiddingAwardReadResult> GetAsync(Guid userId, long requestId,
        CancellationToken cancellationToken) => repository.GetAsync(userId, requestId, cancellationToken);
}
