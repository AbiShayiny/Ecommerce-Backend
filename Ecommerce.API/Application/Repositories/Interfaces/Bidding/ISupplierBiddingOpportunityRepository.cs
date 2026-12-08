using Ecommerce_Backend.Application.DTOs.Bidding;

namespace Ecommerce_Backend.Application.Repositories.Interfaces.Bidding;

public interface ISupplierBiddingOpportunityRepository
{
    Task<SupplierBiddingOpportunityPage?> ListAsync(
        Guid applicationUserId, SupplierBiddingOpportunityQuery query,
        DateTimeOffset nowUtc, CancellationToken cancellationToken);

    Task<SupplierBiddingOpportunityDetailResponse?> GetByIdAsync(
        Guid applicationUserId, long opportunityId,
        DateTimeOffset nowUtc, CancellationToken cancellationToken);
}
