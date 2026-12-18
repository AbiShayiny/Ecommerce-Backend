using Ecommerce_Backend.Application.DTOs.Bidding;
using Ecommerce_Backend.Application.Repositories.Interfaces.Bidding;
using Ecommerce_Backend.Application.Services.Interfaces.Bidding;

namespace Ecommerce_Backend.Application.Services.Implementations.Bidding;

public sealed class SupplierBiddingOpportunityService(
    ISupplierBiddingOpportunityRepository repository, TimeProvider clock)
    : ISupplierBiddingOpportunityService
{
    public Task<SupplierBiddingOpportunityPage?> ListAsync(
        Guid applicationUserId, SupplierBiddingOpportunityQuery query,
        CancellationToken cancellationToken)
    {
        if (applicationUserId == Guid.Empty)
        {
            return Task.FromResult<SupplierBiddingOpportunityPage?>(null);
        }

        return repository.ListAsync(
            applicationUserId, query, clock.GetUtcNow().ToUniversalTime(), cancellationToken);
    }

    public Task<SupplierBiddingOpportunityDetailResponse?> GetByIdAsync(
        Guid applicationUserId, long opportunityId, CancellationToken cancellationToken)
    {
        if (applicationUserId == Guid.Empty || opportunityId <= 0)
        {
            return Task.FromResult<SupplierBiddingOpportunityDetailResponse?>(null);
        }

        return repository.GetByIdAsync(
            applicationUserId, opportunityId, clock.GetUtcNow().ToUniversalTime(), cancellationToken);
    }
}
