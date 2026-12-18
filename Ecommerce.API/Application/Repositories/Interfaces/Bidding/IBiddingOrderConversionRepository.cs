using Ecommerce_Backend.Application.DTOs.Bidding;

namespace Ecommerce_Backend.Application.Repositories.Interfaces.Bidding;

public interface IBiddingOrderConversionRepository
{
    Task<BiddingOrderConversionResult> ConvertAsync(Guid buyerUserId, long requestId,
        ConvertBiddingAwardToOrdersRequest input, CancellationToken cancellationToken);
    Task<BiddingOrderConversionResult> ConvertAsync(Guid buyerUserId, Guid idempotencyKey, long requestId,
        ConvertBiddingAwardToOrdersRequest input, CancellationToken cancellationToken);
    Task<BiddingConversionOperationStatus> GetOperationAsync(Guid buyerUserId, Guid idempotencyKey,
        CancellationToken cancellationToken);
}
