using Ecommerce_Backend.Application.DTOs.Bidding;

namespace Ecommerce_Backend.Application.Services.Interfaces.Bidding;

public interface ISupplierBiddingOpportunityService
{
    Task<SupplierBiddingOpportunityPage?> ListAsync(
        Guid applicationUserId, SupplierBiddingOpportunityQuery query,
        CancellationToken cancellationToken);

    Task<SupplierBiddingOpportunityDetailResponse?> GetByIdAsync(
        Guid applicationUserId, long opportunityId,
        CancellationToken cancellationToken);
}
