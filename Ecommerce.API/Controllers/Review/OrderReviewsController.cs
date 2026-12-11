using Ecommerce_Backend.Application.DTOs.Review;
using Ecommerce_Backend.Application.Repositories.Interfaces.Review;
using Ecommerce_Backend.Application.Services.Implementations.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Review;
using Ecommerce_Backend.Configuration;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Domain.Entities.Order;
using Ecommerce_Backend.Infrastructure.Data;
using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Data;
using System.Security.Cryptography;
using Ecommerce_Backend.Application.Repositories.Implementations.Review;
using Ecommerce_Backend.Domain.Entities.Review;

namespace Ecommerce_Backend.Controllers.Review;

[ApiController]
[Authorize(Roles = UserRoles.Buyer)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class OrderReviewsController(
    IReviewCreationService reviews, IValidator<CreateReviewRequest> validator,
    ApplicationDbContext dbContext,
    ILogger<OrderReviewsController> logger) : ControllerBase
{
    [HttpGet("/api/review-operations/{operationId?}")]
    public async Task<IActionResult> GetOperation(string? operationId, [FromQuery] Guid? orderId,
        [FromQuery] int? productId, CancellationToken cancellationToken)
    {
        var account = HttpContext.Features.Get<AuthenticatedJwtAccount>();
        if (account is null || !Guid.TryParse(User.FindFirst(JwtOptions.SessionClaimType)?.Value, out var sessionId))
            return Unauthorized();
        if (operationId is null)
            return await DiscoverOperations(account, sessionId, orderId, productId, cancellationToken);
        if (!Guid.TryParseExact(operationId, "D", out var parsed) || parsed == Guid.Empty)
            return BadRequest(new ProblemDetails { Title = "Operation identifier must be a non-empty GUID." });
        try
        {
            var access = await ReviewBuyerAccess.CheckAsync(dbContext, account, sessionId, TimeProvider.System, cancellationToken);
            if (access == ReviewBuyerAccess.Outcome.Unauthorized) return Unauthorized();
            if (access == ReviewBuyerAccess.Outcome.Forbidden) return Forbid();
            var receipt = await dbContext.ReviewOperationReceipts.AsNoTracking()
                .SingleOrDefaultAsync(row => row.OperationId == parsed && row.BuyerUserId == account.UserId, cancellationToken);
            if (receipt is null) return NotFound(new ProblemDetails { Title = "Operation outcome is not established." });
            return Ok(new { status = "committed", action = receipt.Action, orderId = receipt.OrderId,
                productId = receipt.ProductId, reviewId = receipt.ReviewId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                version = receipt.VersionTicks is { } ticks ? ReviewVersionTag(ticks) : null });
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception exception) when (SqlServerAvailability.IsUnavailable(exception))
        {
            logger.LogWarning("Review operation lookup is temporarily unavailable.");
            return Problem(statusCode: 503, title: "Review operation lookup is temporarily unavailable.");
        }
    }

    /// <summary>
    /// Discovers durable review commits for an owned order item on another device.
    /// An empty list does not establish the outcome of legacy writes that had no operation ID.
    /// </summary>
    [NonAction]
    [ProducesResponseType<ReviewOperationDiscoveryResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> DiscoverOperations(
        AuthenticatedJwtAccount account, Guid sessionId, Guid? orderId, int? productId,
        CancellationToken cancellationToken)
    {
        if (orderId is null || orderId == Guid.Empty || productId is null || productId <= 0)
            return BadRequest(new ProblemDetails { Title = "A non-empty order ID and positive product ID are required." });

        try
        {
            var access = await ReviewBuyerAccess.CheckAsync(
                dbContext, account, sessionId, TimeProvider.System, cancellationToken);
            if (access == ReviewBuyerAccess.Outcome.Unauthorized) return Unauthorized();
            if (access == ReviewBuyerAccess.Outcome.Forbidden) return Forbid();

            var ownedOrderId = orderId.Value;
            var ownedProductId = productId.Value;
            var ownsItem = await dbContext.Orders.AsNoTracking().AnyAsync(order =>
                order.Id == ownedOrderId && order.BuyerUserId == account.UserId &&
                dbContext.Set<OrderItem>().Any(item => item.OrderId == ownedOrderId && item.ProductId == ownedProductId),
                cancellationToken);
            if (!ownsItem) return NotFound();

            var receipts = await dbContext.ReviewOperationReceipts.AsNoTracking()
                .Where(row => row.BuyerUserId == account.UserId && row.OrderId == ownedOrderId && row.ProductId == ownedProductId)
                .OrderByDescending(row => row.CompletedAtUtc)
                .ThenByDescending(row => row.OperationId)
                .Take(20)
                .Select(row => new ReviewOperationReceiptResponse(
                    row.OperationId.ToString("D"), row.Action, row.OrderId, row.ProductId,
                    row.ReviewId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    row.VersionTicks == null ? null : ReviewVersionTag(row.VersionTicks.Value),
                    row.CompletedAtUtc))
                .ToArrayAsync(cancellationToken);

            return Ok(new ReviewOperationDiscoveryResponse(receipts));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception exception) when (SqlServerAvailability.IsUnavailable(exception))
        {
            logger.LogWarning("Review operation discovery is temporarily unavailable.");
            return Problem(statusCode: 503, title: "Review operation discovery is temporarily unavailable.");
        }
    }

    [HttpGet("/api/orders/{orderId:guid}/reviews/{productId:int}")]
    [ProducesResponseType<ProductReviewResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status500InternalServerError)]
    public async Task<ActionResult<ProductReviewResponse>> GetOwned(
        Guid orderId, int productId, CancellationToken cancellationToken)
    {
        var account = HttpContext.Features.Get<AuthenticatedJwtAccount>();
        if (account is null || !Guid.TryParse(User.FindFirst(JwtOptions.SessionClaimType)?.Value, out _))
            return Unauthorized();
        if (orderId == Guid.Empty || productId <= 0) return NotFound();
        try
        {
            var belongsToBuyer = await dbContext.Orders.AsNoTracking().AnyAsync(
                order => order.Id == orderId && order.BuyerUserId == account.UserId, cancellationToken);
            if (!belongsToBuyer) return NotFound();
            var review = await dbContext.Reviews.AsNoTracking()
                .Where(candidate => candidate.OrderId == orderId && candidate.ProductId == productId &&
                    dbContext.Set<OrderItem>().Any(item => item.OrderId == orderId && item.ProductId == productId))
                .Select(candidate => new { Response = new ProductReviewResponse(
                    candidate.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), candidate.Rating,
                    candidate.Comment, candidate.CreatedAtUtc, "Anonymous"), Version = candidate.ModifiedAtUtc ?? candidate.CreatedAtUtc })
                .SingleOrDefaultAsync(cancellationToken);
            if (review is null) return NotFound();
            Response.Headers.ETag = ReviewVersionTag(review.Version.UtcTicks);
            return Ok(review.Response);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception exception) when (SqlServerAvailability.IsUnavailable(
            exception is (DbUpdateException or InvalidOperationException) && exception.InnerException is { } cause ? cause : exception))
        {
            logger.LogWarning("Buyer review lookup is temporarily unavailable.");
            return Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: "Review lookup is temporarily unavailable.");
        }
        catch (Exception)
        {
            logger.LogError("Buyer review lookup failed. Request ID {RequestId}.", HttpContext.TraceIdentifier);
            return Problem(statusCode: StatusCodes.Status500InternalServerError, title: "Unable to read the review.");
        }
    }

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

        Guid? operationId = null;
        if (Request.Headers.TryGetValue("Review-Operation-Id", out var operationValues))
        {
            if (operationValues.Count != 1 || !Guid.TryParseExact(operationValues[0], "D", out var parsed) || parsed == Guid.Empty)
                return BadRequest(new ProblemDetails { Title = "Review-Operation-Id must be a non-empty GUID." });
            operationId = parsed;
        }

        try
        {
            if (operationId is { } operation)
            {
                var fingerprint = ReviewOperationBinding.Create(account.UserId, orderId, request.ProductId, request.Rating, request.Comment);
                await using var transaction = await dbContext.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
                var access = await ReviewBuyerAccess.CheckAsync(dbContext, account, sessionId, TimeProvider.System, cancellationToken);
                if (access == ReviewBuyerAccess.Outcome.Unauthorized) return Unauthorized();
                if (access == ReviewBuyerAccess.Outcome.Forbidden) return Forbid();
                var existing = await dbContext.ReviewOperationReceipts.FromSqlInterpolated($"""
                    SELECT * FROM dbo.ReviewOperationReceipts WITH (UPDLOCK, HOLDLOCK)
                    WHERE OperationId = {operation}
                    """).AsNoTracking().SingleOrDefaultAsync(cancellationToken);
                if (existing is not null)
                {
                    if (existing.BuyerUserId != account.UserId || !CryptographicOperations.FixedTimeEquals(existing.RequestHash, fingerprint))
                        return Problem(statusCode: 409, title: "Review operation identifier is unavailable.");
                    return Problem(statusCode: 409, title: "The review operation already committed.",
                        extensions: new Dictionary<string, object?> { ["code"] = "ReviewOperationCommitted" });
                }
                var result = await reviews.CreateAsync(orderId, request, account, sessionId, cancellationToken);
                if (result.Outcome != ReviewCreationOutcome.Created) return result.Outcome switch
                {
                    ReviewCreationOutcome.Unauthorized => Unauthorized(),
                    ReviewCreationOutcome.Forbidden => Forbid(),
                    ReviewCreationOutcome.NotFound => NotFound(),
                    ReviewCreationOutcome.PurchaseNotEligible => ReviewConflict(result.Outcome, "The purchase is not eligible for a review."),
                    ReviewCreationOutcome.ReviewAlreadyExists => ReviewConflict(result.Outcome, "A review already exists for this order item."),
                    _ => throw new InvalidOperationException("Unexpected review creation outcome.")
                };
                if (result.Review is null || !long.TryParse(result.Review.Id, out var reviewId) || reviewId <= 0)
                    throw new InvalidOperationException("Created review identity is unavailable.");
                dbContext.ReviewOperationReceipts.Add(new ReviewOperationReceipt
                {
                    OperationId = operation, BuyerUserId = account.UserId, RequestHash = fingerprint,
                    Action = "create", OrderId = orderId, ProductId = request.ProductId,
                    ReviewId = reviewId, VersionTicks = result.Review.CreatedAtUtc.UtcTicks,
                    CompletedAtUtc = DateTimeOffset.UtcNow
                });
                await dbContext.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                return CreatedWithVersion(result.Review);
            }
            var legacyResult = await reviews.CreateAsync(orderId, request, account, sessionId, cancellationToken);
            return legacyResult.Outcome switch
            {
                ReviewCreationOutcome.Created => CreatedWithVersion(legacyResult.Review),
                ReviewCreationOutcome.Unauthorized => Unauthorized(),
                ReviewCreationOutcome.Forbidden => Forbid(),
                ReviewCreationOutcome.NotFound => NotFound(),
                ReviewCreationOutcome.PurchaseNotEligible => ReviewConflict(legacyResult.Outcome, "The purchase is not eligible for a review."),
                ReviewCreationOutcome.ReviewAlreadyExists => ReviewConflict(legacyResult.Outcome, "A review already exists for this order item."),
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

    private ActionResult<ProductReviewResponse> CreatedWithVersion(ProductReviewResponse? review)
    {
        if (review is null) return Problem(statusCode: 500, title: "The created review could not be verified.");
        Response.Headers.ETag = ReviewVersionTag(review.CreatedAtUtc.UtcTicks);
        return StatusCode(StatusCodes.Status201Created, review);
    }

    internal static string ReviewVersionTag(long ticks) => $"\"review-{ticks.ToString(System.Globalization.CultureInfo.InvariantCulture)}\"";
}
