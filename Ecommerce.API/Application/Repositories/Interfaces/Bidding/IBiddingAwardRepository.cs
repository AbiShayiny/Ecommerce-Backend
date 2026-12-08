using Ecommerce_Backend.Application.DTOs.Bidding;

namespace Ecommerce_Backend.Application.Repositories.Interfaces.Bidding;

public interface IBiddingAwardRepository
{
    Task<BiddingAwardResult> CreateAsync(Guid applicationUserId, long requestId,
        CreateBiddingAwardRequest input, CancellationToken cancellationToken);
    Task<BiddingAwardReadResult> GetAsync(Guid applicationUserId, long requestId,
        CancellationToken cancellationToken);
}
