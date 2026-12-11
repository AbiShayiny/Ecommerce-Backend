using System.Data;
using Ecommerce_Backend.Application.Repositories.Interfaces.Review;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Domain.Entities.Order;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using ReviewEntity = Ecommerce_Backend.Domain.Entities.Review.Review;

namespace Ecommerce_Backend.Application.Repositories.Implementations.Review;

public sealed class ReviewCreationRepository(ApplicationDbContext db, TimeProvider clock) : IReviewCreationRepository
{
    public async Task<ReviewCreationOutcome> CreateAsync(
        ReviewEntity review, AuthenticatedJwtAccount account, Guid sessionId, CancellationToken cancellationToken)
    {
        await using var transaction = db.Database.CurrentTransaction is null
            ? await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken)
            : null;

        // Match the payment and pickup lock order, and serialize writers for the same purchase.
        var order = await db.Orders.FromSqlInterpolated($"""
            SELECT * FROM [dbo].[Orders] WITH (UPDLOCK, HOLDLOCK)
            WHERE [Id] = {review.OrderId} AND [BuyerUserId] = {account.UserId}
            """).AsNoTracking().Include(order => order.Payment).SingleOrDefaultAsync(cancellationToken);

        var access = await ReviewBuyerAccess.CheckAsync(db, account, sessionId, clock, cancellationToken);
        if (access == ReviewBuyerAccess.Outcome.Unauthorized)
        {
            return ReviewCreationOutcome.Unauthorized;
        }
        if (access == ReviewBuyerAccess.Outcome.Forbidden)
        {
            return ReviewCreationOutcome.Forbidden;
        }

        if (order is null || !await db.Set<OrderItem>().AnyAsync(item =>
            item.OrderId == review.OrderId && item.ProductId == review.ProductId, cancellationToken))
        {
            return ReviewCreationOutcome.NotFound;
        }

        if (!order.HasVerifiedReviewPurchase())
        {
            return ReviewCreationOutcome.PurchaseNotEligible;
        }

        if (await db.Reviews.AnyAsync(existing =>
            existing.OrderId == review.OrderId && existing.ProductId == review.ProductId, cancellationToken))
        {
            return ReviewCreationOutcome.ReviewAlreadyExists;
        }

        db.Reviews.Add(review);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException sql &&
            sql.Errors.Cast<SqlError>().Any(error => IsDuplicateReview(error.Number, error.Message)))
        {
            db.Entry(review).State = EntityState.Detached;
            return ReviewCreationOutcome.ReviewAlreadyExists;
        }

        if (transaction is not null) await transaction.CommitAsync(cancellationToken);
        return ReviewCreationOutcome.Created;
    }

    internal static bool IsDuplicateReview(int number, string message) =>
        number is 2601 or 2627 &&
        message.Contains("'dbo.Reviews'", StringComparison.Ordinal) &&
        message.Contains("'IX_Reviews_OrderId_ProductId'", StringComparison.Ordinal);
}
