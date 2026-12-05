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
public sealed class OrderReviewsController(
    IReviewCreationService reviews, IValidator<CreateReviewRequest> validator,
    ILogger<OrderReviewsController> logger) : ControllerBase
{
    [HttpPost("/api/orders/{orderId:guid}/review")]
    [ProducesResponseType<ProductReviewResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status500InternalServerError)]
    public async Task<ActionResult<ProductReviewResponse>> Create(
        Guid orderId, [FromBody] CreateReviewRequest request, CancellationToken cancellationToken)
    {
        var account = HttpContext.Features.Get<AuthenticatedJwtAccount>();
        if (account is null || !Guid.TryParse(User.FindFirst(JwtOptions.SessionClaimType)?.Value, out var sessionId))
        {
            return Unauthorized();
        }

        if (orderId == Guid.Empty)
        {
            ModelState.AddModelError(nameof(orderId), "Order ID must be non-empty.");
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
            var result = await reviews.CreateAsync(orderId, request, account, sessionId, cancellationToken);
            return result.Outcome switch
            {
                ReviewCreationOutcome.Created => StatusCode(StatusCodes.Status201Created, result.Review),
                ReviewCreationOutcome.Unauthorized => Unauthorized(),
                ReviewCreationOutcome.Forbidden => Forbid(),
                ReviewCreationOutcome.NotFound => NotFound(),
                ReviewCreationOutcome.PurchaseNotEligible => ReviewConflict(result.Outcome, "The purchase is not eligible for a review."),
                ReviewCreationOutcome.ReviewAlreadyExists => ReviewConflict(result.Outcome, "A review already exists for this order item."),
                _ => throw new InvalidOperationException("Unexpected review creation outcome.")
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
            logger.LogWarning("Review creation is temporarily unavailable.");
            return Problem(statusCode: 503, title: "Review creation is temporarily unavailable.");
        }
        catch (Exception)
        {
            logger.LogError("Review creation failed. Request ID {RequestId}.", HttpContext.TraceIdentifier);
            return Problem(statusCode: 500, title: "Unable to create the review.");
        }
    }

    private ObjectResult ReviewConflict(ReviewCreationOutcome outcome, string title) =>
        Problem(statusCode: 409, title: title, extensions: new Dictionary<string, object?> { ["code"] = outcome.ToString() });
}
