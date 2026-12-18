using System.Data;
using Ecommerce_Backend.Application.DTOs.Bidding;
using Ecommerce_Backend.Application.Repositories.Interfaces.Bidding;
using Ecommerce_Backend.Domain.Entities.Bidding;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Ecommerce_Backend.Application.Repositories.Implementations.Bidding;

public sealed class BiddingRequestRepository(ApplicationDbContext db) : IBiddingRequestRepository
{
    public Task<int?> FindBuyerIdAsync(Guid userId, CancellationToken cancellationToken) =>
        db.Buyers.Where(buyer => buyer.ApplicationUserId == userId)
            .Select(buyer => (int?)buyer.Id).SingleOrDefaultAsync(cancellationToken);

    public Task<BiddingRequest?> FindAsync(int buyerId, long id, bool forUpdate, CancellationToken cancellationToken)
    {
        var requests = forUpdate
            ? db.Set<BiddingRequest>().FromSqlInterpolated($"""
                SELECT * FROM [dbo].[BiddingRequests] WITH (UPDLOCK, HOLDLOCK)
                WHERE [BuyerId] = {buyerId} AND [Id] = {id}
                """)
            : db.Set<BiddingRequest>().AsNoTracking().Where(request => request.BuyerId == buyerId && request.Id == id);
        return requests.Include(request => request.Items).SingleOrDefaultAsync(cancellationToken);
    }

    public async Task<BiddingRequestPage> ListAsync(int buyerId, BiddingRequestQuery query, DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var summaries = db.Set<BiddingRequest>().AsNoTracking().Where(request => request.BuyerId == buyerId)
            .Select(request => new { Request = request, Status =
                request.Status == BiddingRequestStatus.Open || request.Status == BiddingRequestStatus.Scheduled
                    ? request.EndAtUtc <= now ? BiddingRequestStatus.Closed
                        : request.StartAtUtc > now ? BiddingRequestStatus.Scheduled : BiddingRequestStatus.Open
                    : request.Status });
        if (query.Status is { } status)
        {
            summaries = summaries.Where(request => request.Status == status);
        }

        var total = await summaries.CountAsync(cancellationToken);
        var offset = (int)(((long)query.Page - 1) * query.PageSize);
        var items = await summaries.OrderByDescending(row => row.Request.CreatedAtUtc)
            .ThenByDescending(row => row.Request.Id).Skip(offset).Take(query.PageSize)
            .Select(row => new BiddingRequestSummary(row.Request.Id, row.Request.Title, row.Status,
                row.Request.Items.Count, row.Request.CreatedAtUtc, row.Request.UpdatedAtUtc,
                row.Request.StartAtUtc, row.Request.EndAtUtc)).ToListAsync(cancellationToken);
        return new BiddingRequestPage(items, query.Page, query.PageSize, total);
    }

    public Task<IDbContextTransaction> BeginWriteAsync(CancellationToken cancellationToken) =>
        db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);

    public void Add(BiddingRequest request) => db.Set<BiddingRequest>().Add(request);
    public void Remove(BiddingRequest request) => db.Set<BiddingRequest>().Remove(request);
    public void MarkDraftEdited(BiddingRequest request) => db.Entry(request).Property(value => value.UpdatedAtUtc).IsModified = true;
    public void AddExtension(BiddingRequestExtension extension) => db.Set<BiddingRequestExtension>().Add(extension);
    public Task SaveAsync(CancellationToken cancellationToken) => db.SaveChangesAsync(cancellationToken);
}
