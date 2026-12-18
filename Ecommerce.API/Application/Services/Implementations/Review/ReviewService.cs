using System.Data;
using Ecommerce_Backend.Application.DTOs.Review;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Category;
using Ecommerce_Backend.Application.Services.Interfaces.Review;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Domain.Entities.Review;
using Ecommerce_Backend.Domain.Enums.Order;
using Ecommerce_Backend.Domain.Enums.Payment;
using Ecommerce_Backend.Domain.Enums.Product;
using Ecommerce_Backend.Domain.Enums.Review;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using ReviewEntity = Ecommerce_Backend.Domain.Entities.Review.Review;

namespace Ecommerce_Backend.Application.Services.Implementations.Review;

public sealed class ReviewService(ApplicationDbContext dbContext, ICategoryService categories) : IReviewService
{
    public async Task<ReviewMutationResult> CreateAsync(Guid orderId, int productId, AuthenticatedJwtAccount account,
        ReviewWriteRequest request, CancellationToken cancellationToken)
    {
        if (!await IsEligibleRoleAsync(account, UserRoles.Buyer, cancellationToken)) return new(ReviewMutationStatus.Forbidden);
        await using var transaction = await dbContext.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        var order = await dbContext.Orders.Include(item => item.Items).Include(item => item.Payment)
            .SingleOrDefaultAsync(item => item.Id == orderId && item.BuyerUserId == account.UserId, cancellationToken);
        if (order is null || order.PaymentState != OrderPaymentState.PaymentConfirmed || order.Payment?.Status != PaymentStatus.Paid ||
            !order.CollectedAtUtc.HasValue || !order.Items.Any(item => item.ProductId == productId))
            return new(ReviewMutationStatus.NotFound);
        if (await dbContext.Reviews.AnyAsync(review => review.OrderId == orderId && review.ProductId == productId, cancellationToken))
            return new(ReviewMutationStatus.Conflict);

        var now = DateTime.UtcNow;
        var review = new ReviewEntity(account.UserId, orderId, productId, request.Rating, request.Comment, now);
        dbContext.Reviews.Add(review);
        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new(ReviewMutationStatus.Created, await MapBuyerResponseAsync(review, cancellationToken));
    }

    public async Task<ReviewMutationResult> UpdateAsync(int reviewId, AuthenticatedJwtAccount account,
        ReviewWriteRequest request, string? expectedETag, CancellationToken cancellationToken)
    {
        if (!await IsEligibleRoleAsync(account, UserRoles.Buyer, cancellationToken)) return new(ReviewMutationStatus.Forbidden);
        await using var transaction = await dbContext.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        var review = await dbContext.Reviews.SingleOrDefaultAsync(item => item.Id == reviewId && item.BuyerUserId == account.UserId, cancellationToken);
        if (review is null) return new(ReviewMutationStatus.NotFound);
        if (!MatchesETag(review, expectedETag)) return new(ReviewMutationStatus.Conflict);
        review.UpdateByBuyer(request.Rating, request.Comment, DateTime.UtcNow);
        try { await dbContext.SaveChangesAsync(cancellationToken); }
        catch (DbUpdateConcurrencyException) { return new(ReviewMutationStatus.Conflict); }
        await transaction.CommitAsync(cancellationToken);
        return new(ReviewMutationStatus.Updated, await MapBuyerResponseAsync(review, cancellationToken));
    }

    public async Task<ReviewMutationResult> DeleteAsync(int reviewId, AuthenticatedJwtAccount account,
        string? expectedETag, CancellationToken cancellationToken)
    {
        if (!await IsEligibleRoleAsync(account, UserRoles.Buyer, cancellationToken)) return new(ReviewMutationStatus.Forbidden);
        await using var transaction = await dbContext.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        var review = await dbContext.Reviews.SingleOrDefaultAsync(item => item.Id == reviewId && item.BuyerUserId == account.UserId, cancellationToken);
        if (review is null) return new(ReviewMutationStatus.NotFound);
        if (!MatchesETag(review, expectedETag)) return new(ReviewMutationStatus.Conflict);
        dbContext.Reviews.Remove(review);
        try { await dbContext.SaveChangesAsync(cancellationToken); }
        catch (DbUpdateConcurrencyException) { return new(ReviewMutationStatus.Conflict); }
        await transaction.CommitAsync(cancellationToken);
        return new(ReviewMutationStatus.Deleted);
    }

    public async Task<BuyerReviewsPageResponse?> ListMineAsync(AuthenticatedJwtAccount account, int page, int pageSize,
        CancellationToken cancellationToken)
    {
        if (!await IsEligibleRoleAsync(account, UserRoles.Buyer, cancellationToken)) return null;
        var query = from review in dbContext.Reviews.AsNoTracking()
                    join product in dbContext.Set<Ecommerce_Backend.Domain.Entities.Product.Product>().AsNoTracking()
                        on review.ProductId equals product.Id
                    where review.BuyerUserId == account.UserId
                    orderby review.UpdatedAtUtc descending, review.Id descending
                    select new BuyerReviewResponse
                    {
                        Id = review.Id, ProductId = review.ProductId, ProductName = product.Name, OrderId = review.OrderId,
                        Rating = review.Rating, Comment = review.Comment, CreatedAtUtc = review.CreatedAtUtc,
                        UpdatedAtUtc = review.UpdatedAtUtc, ModerationStatus = review.ModerationStatus,
                        ModerationReason = review.ModerationReason, ModeratedAtUtc = review.ModeratedAtUtc,
                        ETag = ToETag(review.RowVersion)
                    };
        var total = await dbContext.Reviews.CountAsync(review => review.BuyerUserId == account.UserId, cancellationToken);
        var items = await query.Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(cancellationToken);
        return new BuyerReviewsPageResponse { Items = items, Page = page, PageSize = pageSize, TotalCount = total, TotalPages = (int)Math.Ceiling(total / (double)pageSize) };
    }

    public async Task<PublicReviewsPageResponse?> ListPublicAsync(int productId, int page, int pageSize,
        CancellationToken cancellationToken)
    {
        var eligibleCategoryIds = (await categories.ListPublicAsync(cancellationToken)).Select(category => category.Id).ToArray();
        var productExists = await dbContext.Set<Ecommerce_Backend.Domain.Entities.Product.Product>().AsNoTracking()
            .AnyAsync(product => product.Id == productId && product.Status == ProductStatus.Published &&
                product.ModerationStatus == ProductModerationStatus.Active && eligibleCategoryIds.Contains(product.CategoryId), cancellationToken);
        if (!productExists) return null;

        var reviews = dbContext.Reviews.AsNoTracking().Where(review => review.ProductId == productId && review.ModerationStatus == ReviewModerationStatus.Approved);
        var total = await reviews.CountAsync(cancellationToken);
        var average = total == 0 ? null : (decimal?)await reviews.AverageAsync(review => (double)review.Rating, cancellationToken);
        var items = await (from review in reviews
                           join buyer in dbContext.Buyers.AsNoTracking() on review.BuyerUserId equals buyer.ApplicationUserId into buyers
                           from buyer in buyers.DefaultIfEmpty()
                           orderby review.CreatedAtUtc descending, review.Id descending
                           select new PublicReviewResponse
                           {
                               Id = review.Id, Rating = review.Rating, Comment = review.Comment, CreatedAtUtc = review.CreatedAtUtc,
                               ReviewerDisplayName = buyer == null || string.IsNullOrWhiteSpace(buyer.FullName) ? "Anonymous" : buyer.FullName
                           }).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(cancellationToken);
        return new PublicReviewsPageResponse { Items = items, Page = page, PageSize = pageSize, TotalReviewCount = total,
            TotalPages = (int)Math.Ceiling(total / (double)pageSize), AverageRating = average.HasValue ? decimal.Round(average.Value, 2) : null };
    }

    public async Task<AdminReviewsPageResponse> ListAdminAsync(AdminReviewListQuery query, CancellationToken cancellationToken)
    {
        var reviews = AdminQuery(query);
        var total = await reviews.CountAsync(cancellationToken);
        var items = await ProjectAdmin(reviews).Skip((query.Page - 1) * query.PageSize).Take(query.PageSize).ToListAsync(cancellationToken);
        return new AdminReviewsPageResponse { Items = items, Page = query.Page, PageSize = query.PageSize, TotalCount = total,
            TotalPages = (int)Math.Ceiling(total / (double)query.PageSize) };
    }

    public async Task<AdminReviewResponse?> GetAdminAsync(int reviewId, CancellationToken cancellationToken) =>
        await ProjectAdmin(dbContext.Reviews.AsNoTracking().Where(review => review.Id == reviewId)).SingleOrDefaultAsync(cancellationToken);

    public async Task<ReviewModerationResult> ModerateAsync(int reviewId, Guid adminUserId, ReviewModerationStatus status,
        string? reason, string? expectedETag, CancellationToken cancellationToken)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        var review = await dbContext.Reviews.SingleOrDefaultAsync(item => item.Id == reviewId, cancellationToken);
        if (review is null) return new(ReviewModerationStatusResult.NotFound);
        if (!MatchesETag(review, expectedETag)) return new(ReviewModerationStatusResult.Conflict);
        var previous = review.ModerationStatus;
        review.Moderate(status, reason, adminUserId, DateTime.UtcNow);
        dbContext.ReviewModerationAudits.Add(new ReviewModerationAudit(review.Id, adminUserId, previous, status, reason, DateTime.UtcNow));
        try { await dbContext.SaveChangesAsync(cancellationToken); }
        catch (DbUpdateConcurrencyException) { return new(ReviewModerationStatusResult.Conflict); }
        await transaction.CommitAsync(cancellationToken);
        return new(ReviewModerationStatusResult.Updated, await GetAdminAsync(reviewId, cancellationToken));
    }

    public async Task<IReadOnlyList<ReviewModerationHistoryResponse>> GetHistoryAsync(int reviewId, CancellationToken cancellationToken) =>
        await dbContext.ReviewModerationAudits.AsNoTracking().Where(audit => audit.ReviewId == reviewId)
            .OrderByDescending(audit => audit.CreatedAtUtc).ThenByDescending(audit => audit.Id)
            .Select(audit => new ReviewModerationHistoryResponse { Id = audit.Id, ReviewId = audit.ReviewId, AdminUserId = audit.AdminUserId,
                PreviousStatus = audit.PreviousStatus, NewStatus = audit.NewStatus, Reason = audit.Reason, CreatedAtUtc = audit.CreatedAtUtc })
            .ToListAsync(cancellationToken);

    private IQueryable<ReviewEntity> AdminQuery(AdminReviewListQuery query)
    {
        var reviews = dbContext.Reviews.AsNoTracking();
        if (query.Status is { } status) reviews = reviews.Where(review => review.ModerationStatus == status);
        if (query.ProductId is { } productId) reviews = reviews.Where(review => review.ProductId == productId);
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var search = query.Search.Trim();
            reviews = reviews.Where(review => (review.Comment != null && review.Comment.Contains(search)) ||
                dbContext.Set<Ecommerce_Backend.Domain.Entities.Product.Product>().Any(product => product.Id == review.ProductId && product.Name.Contains(search)));
        }
        return reviews;
    }

    private IQueryable<AdminReviewResponse> ProjectAdmin(IQueryable<ReviewEntity> reviews) =>
        from review in reviews
        join product in dbContext.Set<Ecommerce_Backend.Domain.Entities.Product.Product>().AsNoTracking() on review.ProductId equals product.Id
        join buyer in dbContext.Buyers.AsNoTracking() on review.BuyerUserId equals buyer.ApplicationUserId into buyers
        from buyer in buyers.DefaultIfEmpty()
        select new AdminReviewResponse
        {
            Id = review.Id, ProductId = review.ProductId, ProductName = product.Name, BuyerUserId = review.BuyerUserId,
            OrderId = review.OrderId, Rating = review.Rating, Comment = review.Comment, CreatedAtUtc = review.CreatedAtUtc,
            UpdatedAtUtc = review.UpdatedAtUtc, ReviewerDisplayName = buyer == null || string.IsNullOrWhiteSpace(buyer.FullName) ? "Anonymous" : buyer.FullName,
            ModerationStatus = review.ModerationStatus, ModerationReason = review.ModerationReason, ModeratedAtUtc = review.ModeratedAtUtc,
            ETag = ToETag(review.RowVersion)
        };

    private async Task<ReviewResponse> MapBuyerResponseAsync(ReviewEntity review, CancellationToken cancellationToken)
    {
        var name = await dbContext.Buyers.AsNoTracking().Where(buyer => buyer.ApplicationUserId == review.BuyerUserId)
            .Select(buyer => buyer.FullName).SingleOrDefaultAsync(cancellationToken);
        return new ReviewResponse { Id = review.Id, ProductId = review.ProductId, OrderId = review.OrderId, Rating = review.Rating,
            Comment = review.Comment, CreatedAtUtc = review.CreatedAtUtc, UpdatedAtUtc = review.UpdatedAtUtc,
            ReviewerDisplayName = string.IsNullOrWhiteSpace(name) ? "Anonymous" : name, ModerationStatus = review.ModerationStatus,
            ModerationReason = review.ModerationReason, ModeratedAtUtc = review.ModeratedAtUtc, ETag = ToETag(review.RowVersion) };
    }

    private async Task<bool> IsEligibleRoleAsync(AuthenticatedJwtAccount account, string role, CancellationToken cancellationToken)
    {
        var valid = await dbContext.Users.AnyAsync(user => user.Id == account.UserId && user.IsActive && user.TokenVersion == account.TokenVersion &&
            (!user.LockoutEnabled || user.LockoutEnd == null || user.LockoutEnd < DateTimeOffset.UtcNow), cancellationToken);
        if (!valid) return false;
        var roles = await (from membership in dbContext.UserRoles join roleEntity in dbContext.Roles on membership.RoleId equals roleEntity.Id
                           where membership.UserId == account.UserId select roleEntity.Name).ToListAsync(cancellationToken);
        return roles.Count == 1 && roles[0] == role;
    }

    private static bool MatchesETag(ReviewEntity review, string? expected) => string.IsNullOrWhiteSpace(expected) ||
        string.Equals(expected.Trim().Trim('"'), ToETag(review.RowVersion).Trim('"'), StringComparison.Ordinal);

    private static string ToETag(byte[] rowVersion) => $"\"{Convert.ToBase64String(rowVersion ?? Array.Empty<byte>())}\"";
}
