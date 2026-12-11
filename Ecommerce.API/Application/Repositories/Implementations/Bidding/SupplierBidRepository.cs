using System.Data;
using Ecommerce_Backend.Application.DTOs.Bidding;
using Ecommerce_Backend.Application.Repositories.Interfaces.Bidding;
using Ecommerce_Backend.Application.Repositories.Interfaces.Product;
using Ecommerce_Backend.Domain.Entities.Bidding;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Ecommerce_Backend.Application.Repositories.Implementations.Bidding;

public sealed class SupplierBidRepository(ApplicationDbContext db, IProductRepository products) : ISupplierBidRepository
{
    public async Task<SupplierBiddingPage<SupplierRequestSummary>> ListRequestsAsync(int supplierId, int[] categoryIds,
        SupplierBiddingQuery query, DateTimeOffset now, CancellationToken ct)
    {
        if (categoryIds.Length == 0)
            return new([], query.Page, query.PageSize, 0);

        var catalogue = products.SupplierBiddingProducts(supplierId, categoryIds);
        var eligible = OpenRequests(now).Select(request => new
        {
            Request = request,
            Applicable = request.Items.Count(item => (!query.CategoryId.HasValue || item.CategoryId == query.CategoryId) &&
                catalogue.Any(product => product.CategoryId == item.CategoryId && product.StockQuantity >= item.Quantity))
        }).Where(row => row.Applicable > 0);
        var total = await eligible.CountAsync(ct);
        var items = await eligible.OrderBy(row => row.Request.EndAtUtc).ThenBy(row => row.Request.Id)
            .Skip((query.Page - 1) * query.PageSize).Take(query.PageSize)
            .Select(row => new SupplierRequestSummary(row.Request.Id, row.Request.Title,
                row.Request.StartAtUtc, row.Request.EndAtUtc, row.Request.Items.Count, row.Applicable)).ToListAsync(ct);
        return new(items, query.Page, query.PageSize, total);
    }

    public Task<BiddingRequest?> FindOpenRequestAsync(long id, DateTimeOffset now, CancellationToken ct) =>
        OpenRequests(now).Include(request => request.Items).SingleOrDefaultAsync(request => request.Id == id, ct);

    private IQueryable<BiddingRequest> OpenRequests(DateTimeOffset now) =>
        db.BiddingRequests.AsNoTracking().Where(request =>
            (request.Status == BiddingRequestStatus.Open || request.Status == BiddingRequestStatus.Scheduled) &&
            request.StartAtUtc <= now && request.EndAtUtc > now);

    public Task<Dictionary<int, int>> EligibleStockByCategoryAsync(int supplierId, int[] categoryIds, CancellationToken ct) =>
        products.SupplierBiddingProducts(supplierId, categoryIds).GroupBy(product => product.CategoryId)
            .Select(group => new { CategoryId = group.Key, Available = group.Max(product => product.StockQuantity) })
            .ToDictionaryAsync(row => row.CategoryId, row => row.Available, ct);

    public Task<Dictionary<int, BidProductStock>> FindProductsAsync(int supplierId, int[] categoryIds,
        int[] productIds, CancellationToken ct) =>
        products.SupplierBiddingProducts(supplierId, categoryIds).Where(product => EF.Constant(productIds).Contains(product.Id))
            .Select(product => new { product.Id, product.CategoryId, product.StockQuantity })
            .ToDictionaryAsync(product => product.Id, product => new BidProductStock(product.CategoryId, product.StockQuantity), ct);

    public Task<SupplierBid?> FindOwnBidForRequestAsync(int supplierId, long requestId, CancellationToken ct) =>
        db.SupplierBids.AsNoTracking().Include(bid => bid.Request).Include(bid => bid.Items)
            .SingleOrDefaultAsync(bid => bid.SupplierId == supplierId && bid.BiddingRequestId == requestId, ct);

    public Task<long?> FindOwnRequestIdAsync(int supplierId, long bidId, CancellationToken ct) =>
        db.SupplierBids.Where(bid => bid.SupplierId == supplierId && bid.Id == bidId)
            .Select(bid => (long?)bid.BiddingRequestId).SingleOrDefaultAsync(ct);

    public Task<SupplierBid?> FindOwnBidAsync(int supplierId, long bidId, bool includeItems, CancellationToken ct)
    {
        IQueryable<SupplierBid> bids = db.SupplierBids.Include(bid => bid.Request);
        if (includeItems)
            bids = bids.Include(bid => bid.Items);
        return bids.SingleOrDefaultAsync(bid => bid.SupplierId == supplierId && bid.Id == bidId, ct);
    }

    public async Task<(IReadOnlyList<SupplierBid> Items, int Total)> ListOwnAsync(
        int supplierId, SupplierBiddingQuery query, CancellationToken ct)
    {
        var bids = db.SupplierBids.AsNoTracking().Where(bid => bid.SupplierId == supplierId);
        if (query.Status is { } status)
            bids = bids.Where(bid => bid.Status == status);
        var total = await bids.CountAsync(ct);
        var page = await bids.OrderByDescending(bid => bid.CreatedAtUtc).ThenByDescending(bid => bid.Id)
            .Skip((query.Page - 1) * query.PageSize).Take(query.PageSize)
            .Include(bid => bid.Request).Include(bid => bid.Items).ToListAsync(ct);
        return (page, total);
    }

    public Task<bool> BidExistsAsync(int supplierId, long requestId, CancellationToken ct) =>
        db.SupplierBids.AnyAsync(bid => bid.SupplierId == supplierId && bid.BiddingRequestId == requestId, ct);

    public Task<IDbContextTransaction> BeginWriteAsync(CancellationToken ct) =>
        db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);

    public Task RemoveItemsAsync(long bidId, CancellationToken ct) =>
        db.SupplierBidItems.Where(item => item.SupplierBidId == bidId).ExecuteDeleteAsync(ct);

    public void Add(SupplierBid bid) => db.SupplierBids.Add(bid);
    public Task SaveAsync(CancellationToken ct) => db.SaveChangesAsync(ct);
}
