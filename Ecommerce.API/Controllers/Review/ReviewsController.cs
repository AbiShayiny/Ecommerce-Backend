using Ecommerce_Backend.Application.DTOs.Review;
using Ecommerce_Backend.Application.Repositories.Interfaces.Review;
using Ecommerce_Backend.Application.Services.Implementations.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Review;
using Ecommerce_Backend.Configuration;
using Ecommerce_Backend.Domain.Constants;
using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Net.Http.Headers;
using Microsoft.EntityFrameworkCore;
using Ecommerce_Backend.Application.Repositories.Implementations.Review;
using Ecommerce_Backend.Domain.Entities.Review;
using Ecommerce_Backend.Infrastructure.Data;
using System.Data;
using System.Security.Cryptography;

namespace Ecommerce_Backend.Controllers.Review;

[ApiController]
[Authorize(Roles = UserRoles.Buyer)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class ReviewsController(IReviewUpdateService reviews, IReviewDeletionService deletions,
    IValidator<UpdateReviewRequest> validator, ILogger<ReviewsController> logger, ApplicationDbContext dbContext) : ControllerBase
{
    [HttpPut("/api/reviews/{reviewId:long}")]
    [ProducesResponseType<ProductReviewResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status500InternalServerError)]
    public async Task<ActionResult<ProductReviewResponse>> Update(
        long reviewId, [FromBody] UpdateReviewRequest request, CancellationToken cancellationToken)
    {
        var account = HttpContext.Features.Get<AuthenticatedJwtAccount>();
        if (account is null || !Guid.TryParse(User.FindFirst(JwtOptions.SessionClaimType)?.Value, out var sessionId))
        {
            return Unauthorized();
        }

        if (reviewId <= 0)
        {
            ModelState.AddModelError(nameof(reviewId), "Review ID must be positive.");
        }

        var validation = await validator.ValidateAsync(request, cancellationToken);
        foreach (var error in validation.Errors)
        {
            ModelState.AddModelError(error.PropertyName, error.ErrorMessage);
        }

        if (!ModelState.IsValid)
        {
            return ValidationProblem(ModelState);
        }

        if (!TryExpectedVersion(out var expectedVersion)) return VersionPreconditionFailure();
        if (!TryOperationId(out var operationId)) return BadRequest(new ProblemDetails { Title = "Review-Operation-Id must be a non-empty GUID." });

        try
        {
            if (operationId is { } operation)
                return await ExecuteWithReceipt(operation, account, sessionId, reviewId, "update",
                    ReviewOperationBinding.Update(account.UserId, reviewId, request.Rating, request.Comment, expectedVersion),
                    async () =>
                    {
                        var updated = await reviews.UpdateAsync(reviewId, request, account, sessionId, cancellationToken, expectedVersion);
                        return updated.Outcome switch
                        {
                            ReviewUpdateOutcome.Success => (ReturnVersioned(updated).Result!, true, updated.VersionTicks),
                            ReviewUpdateOutcome.Unauthorized => (Unauthorized(), false, (long?)null),
                            ReviewUpdateOutcome.Forbidden => (Forbid(), false, (long?)null),
                            ReviewUpdateOutcome.NotFound => (NotFound(), false, (long?)null),
                            ReviewUpdateOutcome.VersionConflict => (Problem(statusCode: 412, title: "The review changed. Reload it before editing."), false, (long?)null),
                            _ => (Problem(statusCode: 409, title: "A concurrent operation interrupted the review update."), false, (long?)null)
                        };
                    }, cancellationToken);
            var result = await reviews.UpdateAsync(reviewId, request, account, sessionId, cancellationToken, expectedVersion);
            return result.Outcome switch
            {
                ReviewUpdateOutcome.Success => ReturnVersioned(result),
                ReviewUpdateOutcome.Unauthorized => Unauthorized(),
                ReviewUpdateOutcome.Forbidden => Forbid(),
                ReviewUpdateOutcome.NotFound => NotFound(),
                ReviewUpdateOutcome.ConcurrentUpdate => Problem(statusCode: 409, title: "A concurrent operation interrupted the review update.",
                    extensions: new Dictionary<string, object?> { ["code"] = nameof(ReviewUpdateOutcome.ConcurrentUpdate) }),
                ReviewUpdateOutcome.VersionConflict => Problem(statusCode: 412, title: "The review changed. Reload it before editing."),
                _ => throw new InvalidOperationException("Unexpected review update outcome.")
            };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception) when (SqlServerAvailability.IsUnavailable(
            exception is (DbUpdateException or InvalidOperationException) && exception.InnerException is { } cause
                ? cause : exception))
        {
            logger.LogWarning("Review update is temporarily unavailable.");
            return Problem(statusCode: 503, title: "Review update is temporarily unavailable.");
        }
        catch (Exception)
        {
            logger.LogError("Review update failed. Request ID {RequestId}.", HttpContext.TraceIdentifier);
            return Problem(statusCode: 500, title: "Unable to update the review.");
        }
    }

    [HttpDelete("/api/reviews/{reviewId:long}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> Delete([FromRoute] long reviewId, CancellationToken cancellationToken)
    {
        var account = HttpContext.Features.Get<AuthenticatedJwtAccount>();
        if (account is null || !Guid.TryParse(User.FindFirst(JwtOptions.SessionClaimType)?.Value, out var sessionId))
        {
            return Unauthorized();
        }

        if (reviewId <= 0)
        {
            ModelState.AddModelError(nameof(reviewId), "Review ID must be positive.");
            return ValidationProblem(ModelState);
        }

        if (!TryExpectedVersion(out var expectedVersion)) return VersionPreconditionFailure();
        if (!TryOperationId(out var operationId)) return BadRequest(new ProblemDetails { Title = "Review-Operation-Id must be a non-empty GUID." });

        try
        {
            if (operationId is { } operation)
                return await ExecuteWithReceipt(operation, account, sessionId, reviewId, "delete",
                    ReviewOperationBinding.Delete(account.UserId, reviewId, expectedVersion),
                    async () =>
                    {
                        var deleted = await deletions.DeleteAsync(reviewId, account, sessionId, cancellationToken, expectedVersion);
                        return deleted switch
                        {
                            ReviewDeletionOutcome.Deleted => ((ActionResult)NoContent(), true, (long?)null),
                            ReviewDeletionOutcome.Unauthorized => (Unauthorized(), false, (long?)null),
                            ReviewDeletionOutcome.Forbidden => (Forbid(), false, (long?)null),
                            ReviewDeletionOutcome.NotFound => (NotFound(), false, (long?)null),
                            ReviewDeletionOutcome.VersionConflict => (Problem(statusCode: 412, title: "The review changed. Reload it before deleting."), false, (long?)null),
                            _ => (Problem(statusCode: 409, title: "A concurrent operation interrupted the review deletion."), false, (long?)null)
                        };
                    }, cancellationToken);
            var outcome = await deletions.DeleteAsync(reviewId, account, sessionId, cancellationToken, expectedVersion);
            return outcome switch
            {
                ReviewDeletionOutcome.Deleted => NoContent(),
                ReviewDeletionOutcome.Unauthorized => Unauthorized(),
                ReviewDeletionOutcome.Forbidden => Forbid(),
                ReviewDeletionOutcome.NotFound => NotFound(),
                ReviewDeletionOutcome.ConcurrentDelete => Problem(statusCode: 409, title: "A concurrent operation interrupted the review deletion.",
                    extensions: new Dictionary<string, object?> { ["code"] = nameof(ReviewDeletionOutcome.ConcurrentDelete) }),
                ReviewDeletionOutcome.VersionConflict => Problem(statusCode: 412, title: "The review changed. Reload it before deleting."),
                _ => throw new InvalidOperationException("Unexpected review deletion outcome.")
            };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception) when (SqlServerAvailability.IsUnavailable(
            exception is (DbUpdateException or InvalidOperationException) && exception.InnerException is { } cause
                ? cause : exception))
        {
            logger.LogWarning("Review deletion is temporarily unavailable.");
            return Problem(statusCode: 503, title: "Review deletion is temporarily unavailable.");
        }
        catch (Exception)
        {
            logger.LogError("Review deletion failed. Request ID {RequestId}.", HttpContext.TraceIdentifier);
            return Problem(statusCode: 500, title: "Unable to delete the review.");
        }
    }

    private bool TryOperationId(out Guid? operation)
    {
        operation = null;
        if (!Request.Headers.TryGetValue("Review-Operation-Id", out var values)) return true;
        if (values.Count != 1 || !Guid.TryParseExact(values[0], "D", out var parsed) || parsed == Guid.Empty) return false;
        operation = parsed;
        return true;
    }

    private async Task<ActionResult> ExecuteWithReceipt(Guid operation, AuthenticatedJwtAccount account, Guid sessionId,
        long reviewId, string action, byte[] hash, Func<Task<(ActionResult Result, bool Success, long? Version)>> mutation,
        CancellationToken cancellationToken)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        var access = await ReviewBuyerAccess.CheckAsync(dbContext, account, sessionId, TimeProvider.System, cancellationToken);
        if (access == ReviewBuyerAccess.Outcome.Unauthorized) return Unauthorized();
        if (access == ReviewBuyerAccess.Outcome.Forbidden) return Forbid();
        var existing = await dbContext.ReviewOperationReceipts.FromSqlInterpolated($"""
            SELECT * FROM dbo.ReviewOperationReceipts WITH (UPDLOCK, HOLDLOCK) WHERE OperationId = {operation}
            """).AsNoTracking().SingleOrDefaultAsync(cancellationToken);
        if (existing is not null)
        {
            if (existing.BuyerUserId != account.UserId || !CryptographicOperations.FixedTimeEquals(existing.RequestHash, hash))
                return Problem(statusCode: 409, title: "Review operation identifier is unavailable.");
            return Problem(statusCode: 409, title: "The review operation already committed.",
                extensions: new Dictionary<string, object?> { ["code"] = "ReviewOperationCommitted" });
        }
        var target = await (from review in dbContext.Reviews.AsNoTracking()
                            join order in dbContext.Orders.AsNoTracking() on review.OrderId equals order.Id
                            where review.Id == reviewId && order.BuyerUserId == account.UserId
                            select new { review.OrderId, review.ProductId }).SingleOrDefaultAsync(cancellationToken);
        if (target is null) return NotFound();
        var result = await mutation();
        if (!result.Success) return result.Result;
        dbContext.ReviewOperationReceipts.Add(new ReviewOperationReceipt
        {
            OperationId = operation, BuyerUserId = account.UserId, RequestHash = hash, Action = action,
            OrderId = target.OrderId, ProductId = target.ProductId, ReviewId = reviewId,
            VersionTicks = result.Version, CompletedAtUtc = DateTimeOffset.UtcNow
        });
        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return result.Result;
    }

    private bool TryExpectedVersion(out long ticks)
    {
        ticks = 0;
        if (!Request.Headers.TryGetValue(HeaderNames.IfMatch, out var values) || values.Count != 1) return false;
        var value = values[0];
        return value is not null && value.Length > 10 && value.StartsWith("\"review-", StringComparison.Ordinal) && value.EndsWith('"') &&
            long.TryParse(value.AsSpan(8, value.Length - 9), System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out ticks) && ticks > 0;
    }

    private ObjectResult VersionPreconditionFailure() =>
        Problem(statusCode: Request.Headers.ContainsKey(HeaderNames.IfMatch) ? 400 : 428,
            title: Request.Headers.ContainsKey(HeaderNames.IfMatch) ? "If-Match must contain one strong review version ETag." : "The If-Match header is required.");

    private ActionResult<ProductReviewResponse> ReturnVersioned(ReviewUpdateResult result)
    {
        if (result.Review is null || result.VersionTicks is null) return Problem(statusCode: 500, title: "The updated review could not be verified.");
        Response.Headers.ETag = OrderReviewsController.ReviewVersionTag(result.VersionTicks.Value);
        return Ok(result.Review);
    }
}
