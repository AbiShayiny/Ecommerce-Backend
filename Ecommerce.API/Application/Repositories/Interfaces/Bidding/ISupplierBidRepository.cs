using Ecommerce_Backend.Application.DTOs.Bidding;
using Ecommerce_Backend.Domain.Entities.Bidding;
using Microsoft.EntityFrameworkCore.Storage;

namespace Ecommerce_Backend.Application.Repositories.Interfaces.Bidding;

public interface ISupplierBidRepository
{
    Task<SupplierBiddingPage<SupplierRequestSummary>> ListRequestsAsync(int supplierId, int[] categoryIds,
        SupplierBiddingQuery query, DateTimeOffset now, CancellationToken ct);
    Task<BiddingRequest?> FindOpenRequestAsync(long id, DateTimeOffset now, CancellationToken ct);
    Task<Dictionary<int, int>> EligibleStockByCategoryAsync(int supplierId, int[] categoryIds, CancellationToken ct);
    Task<Dictionary<int, BidProductStock>> FindProductsAsync(int supplierId, int[] categoryIds, int[] productIds, CancellationToken ct);
    Task<SupplierBid?> FindOwnBidForRequestAsync(int supplierId, long requestId, CancellationToken ct);
    Task<long?> FindOwnRequestIdAsync(int supplierId, long bidId, CancellationToken ct);
    Task<SupplierBid?> FindOwnBidAsync(int supplierId, long bidId, bool includeItems, CancellationToken ct);
    Task<(IReadOnlyList<SupplierBid> Items, int Total)> ListOwnAsync(int supplierId, SupplierBiddingQuery query, CancellationToken ct);
    Task<bool> BidExistsAsync(int supplierId, long requestId, CancellationToken ct);
    Task<IDbContextTransaction> BeginWriteAsync(CancellationToken ct);
    Task RemoveItemsAsync(long bidId, CancellationToken ct);
    void Add(SupplierBid bid);
    Task SaveAsync(CancellationToken ct);
}

public sealed record BidProductStock(int CategoryId, int AvailableQuantity);
