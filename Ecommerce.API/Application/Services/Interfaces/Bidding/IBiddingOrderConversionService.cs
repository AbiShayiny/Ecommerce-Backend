using Ecommerce_Backend.Application.DTOs.Bidding;

namespace Ecommerce_Backend.Application.Services.Interfaces.Bidding;

public interface IBiddingOrderConversionService
{
    Task<BiddingOrderConversionResult> ConvertAsync(Guid buyerUserId, long requestId,
        ConvertBiddingAwardToOrdersRequest input, CancellationToken cancellationToken);
}
