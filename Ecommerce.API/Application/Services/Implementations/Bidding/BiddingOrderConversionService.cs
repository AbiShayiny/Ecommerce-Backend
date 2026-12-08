using Ecommerce_Backend.Application.DTOs.Bidding;
using Ecommerce_Backend.Application.Repositories.Interfaces.Bidding;
using Ecommerce_Backend.Application.Services.Interfaces.Bidding;

namespace Ecommerce_Backend.Application.Services.Implementations.Bidding;

public sealed class BiddingOrderConversionService(IBiddingOrderConversionRepository repository)
    : IBiddingOrderConversionService
{
    public Task<BiddingOrderConversionResult> ConvertAsync(Guid buyerUserId, long requestId,
        ConvertBiddingAwardToOrdersRequest input, CancellationToken cancellationToken) =>
        repository.ConvertAsync(buyerUserId, requestId, input, cancellationToken);
}
