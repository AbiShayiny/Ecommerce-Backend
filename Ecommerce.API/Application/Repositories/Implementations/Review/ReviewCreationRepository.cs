using System.Data;
using Ecommerce_Backend.Application.Repositories.Interfaces.Review;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Domain.Constants;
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
        await using var transaction = await db.Database.BeginTransactionAsync(
            IsolationLevel.Serializable, cancellationToken);

        // Match the payment and pickup lock order, and serialize writers for the same purchase.
        var order = await db.Orders.FromSqlInterpolated($"""
            SELECT * FROM [dbo].[Orders] WITH (UPDLOCK, HOLDLOCK)
            WHERE [Id] = {review.OrderId} AND [BuyerUserId] = {account.UserId}
            """).AsNoTracking().Include(order => order.Payment).SingleOrDefaultAsync(cancellationToken);

        var now = clock.GetUtcNow();
        var accountCurrent = await db.Users.AnyAsync(user => user.Id == account.UserId &&
            user.IsActive && user.TokenVersion == account.TokenVersion &&
            (!user.LockoutEnabled || user.LockoutEnd == null || user.LockoutEnd < now), cancellationToken);
        if (!accountCurrent)
        {
            return ReviewCreationOutcome.Unauthorized;
        }

        var roles = await (from membership in db.UserRoles
                           join role in db.Roles on membership.RoleId equals role.Id
                           where membership.UserId == account.UserId
                           select role.Name).Take(2).ToListAsync(cancellationToken);
        if (roles.Count != 1 || roles[0] != UserRoles.Buyer)
        {
            return ReviewCreationOutcome.Forbidden;
        }

        var buyerExists = await db.Buyers.AnyAsync(buyer => buyer.ApplicationUserId == account.UserId, cancellationToken);
        var sessionCurrent = await db.AuthSessions.AnyAsync(session => session.Id == sessionId &&
            session.UserId == account.UserId && session.Role == UserRoles.Buyer &&
            session.RevokedAtUtc == null && session.IdleExpiresAtUtc > now.UtcDateTime &&
            session.AbsoluteExpiresAtUtc > now.UtcDateTime, cancellationToken);
        if (!buyerExists || !sessionCurrent)
        {
            return ReviewCreationOutcome.Unauthorized;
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

        await transaction.CommitAsync(cancellationToken);
        return ReviewCreationOutcome.Created;
    }

    internal static bool IsDuplicateReview(int number, string message) =>
        number is 2601 or 2627 &&
        message.Contains("'dbo.Reviews'", StringComparison.Ordinal) &&
        message.Contains("'IX_Reviews_OrderId_ProductId'", StringComparison.Ordinal);
}
