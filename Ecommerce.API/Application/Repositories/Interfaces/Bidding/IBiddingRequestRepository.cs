using Ecommerce_Backend.Application.DTOs.Bidding;
using Ecommerce_Backend.Domain.Entities.Bidding;
using Microsoft.EntityFrameworkCore.Storage;

namespace Ecommerce_Backend.Application.Repositories.Interfaces.Bidding;

public interface IBiddingRequestRepository
{
    Task<int?> FindBuyerIdAsync(Guid userId, CancellationToken cancellationToken);
    Task<BiddingRequest?> FindAsync(int buyerId, long id, bool forUpdate, CancellationToken cancellationToken);
    Task<BiddingRequestPage> ListAsync(int buyerId, BiddingRequestQuery query, DateTimeOffset now,
        CancellationToken cancellationToken);
    Task<IDbContextTransaction> BeginWriteAsync(CancellationToken cancellationToken);
    void Add(BiddingRequest request);
    void Remove(BiddingRequest request);
    void MarkDraftEdited(BiddingRequest request);
    void AddExtension(BiddingRequestExtension extension);
    Task SaveAsync(CancellationToken cancellationToken);
}
