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
using Microsoft.EntityFrameworkCore;

namespace Ecommerce_Backend.Controllers.Review;

[ApiController]
[Authorize(Roles = UserRoles.Buyer)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class ReviewsController(IReviewUpdateService reviews, IReviewDeletionService deletions,
    IValidator<UpdateReviewRequest> validator, ILogger<ReviewsController> logger) : ControllerBase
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

        try
        {
            var result = await reviews.UpdateAsync(reviewId, request, account, sessionId, cancellationToken);
            return result.Outcome switch
            {
                ReviewUpdateOutcome.Success => Ok(result.Review),
                ReviewUpdateOutcome.Unauthorized => Unauthorized(),
                ReviewUpdateOutcome.Forbidden => Forbid(),
                ReviewUpdateOutcome.NotFound => NotFound(),
                ReviewUpdateOutcome.ConcurrentUpdate => Problem(statusCode: 409, title: "A concurrent operation interrupted the review update.",
                    extensions: new Dictionary<string, object?> { ["code"] = nameof(ReviewUpdateOutcome.ConcurrentUpdate) }),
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

        try
        {
            var outcome = await deletions.DeleteAsync(reviewId, account, sessionId, cancellationToken);
            return outcome switch
            {
                ReviewDeletionOutcome.Deleted => NoContent(),
                ReviewDeletionOutcome.Unauthorized => Unauthorized(),
                ReviewDeletionOutcome.Forbidden => Forbid(),
                ReviewDeletionOutcome.NotFound => NotFound(),
                ReviewDeletionOutcome.ConcurrentDelete => Problem(statusCode: 409, title: "A concurrent operation interrupted the review deletion.",
                    extensions: new Dictionary<string, object?> { ["code"] = nameof(ReviewDeletionOutcome.ConcurrentDelete) }),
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
}
