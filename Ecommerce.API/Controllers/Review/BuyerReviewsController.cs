using Ecommerce_Backend.Application.DTOs.Review;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Review;
using Ecommerce_Backend.Domain.Constants;
using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Ecommerce_Backend.Controllers.Review;

[ApiController]
[Authorize(Roles = UserRoles.Buyer)]
[Route("api")]
public sealed class BuyerReviewsController(
    IReviewService reviews,
    IValidator<ReviewWriteRequest> writeValidator) : ControllerBase
{
    [HttpPost("orders/{orderId:guid}/review")]
    public async Task<ActionResult<ReviewResponse>> Create(Guid orderId, [FromBody] ReviewWriteRequest request,
        CancellationToken cancellationToken)
    {
        if (!await ValidateAsync(request, cancellationToken)) return ValidationProblem(ModelState);
        var account = HttpContext.Features.Get<AuthenticatedJwtAccount>();
        if (account is null) return Unauthorized();
        var productId = request.ProductId;
        if (productId <= 0) return Problem(statusCode: 400, title: "Product ID must be positive.");
        var result = await reviews.CreateAsync(orderId, productId, account, request, cancellationToken);
        return result.Status switch
        {
            ReviewMutationStatus.Created when result.Review is { } review => Created($"/api/reviews/{review.Id}", review),
            ReviewMutationStatus.Forbidden => Forbid(),
            ReviewMutationStatus.Conflict => Problem(statusCode: 409, title: "A review already exists for this purchase."),
            _ => Problem(statusCode: 404, title: "The eligible collected purchase was not found.")
        };
    }

    [HttpGet("reviews/mine")]
    public async Task<ActionResult<BuyerReviewsPageResponse>> Mine([FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        if (page is < 1 || pageSize is < 1 or > 100) return Problem(statusCode: 400, title: "Invalid review pagination.");
        var account = HttpContext.Features.Get<AuthenticatedJwtAccount>();
        if (account is null) return Unauthorized();
        var result = await reviews.ListMineAsync(account, page, pageSize, cancellationToken);
        return result is null ? Forbid() : Ok(result);
    }

    [HttpPut("reviews/{reviewId:int}")]
    public async Task<ActionResult<ReviewResponse>> Update(int reviewId, [FromBody] ReviewWriteRequest request,
        CancellationToken cancellationToken)
    {
        if (reviewId <= 0) return NotFound();
        if (!await ValidateAsync(request, cancellationToken)) return ValidationProblem(ModelState);
        var account = HttpContext.Features.Get<AuthenticatedJwtAccount>();
        if (account is null) return Unauthorized();
        var result = await reviews.UpdateAsync(reviewId, account, request, Request.Headers.IfMatch.FirstOrDefault(), cancellationToken);
        if (result.Review is { } updatedReview) SetETag(updatedReview.ETag);
        return result.Status switch
        {
            ReviewMutationStatus.Updated when result.Review is { } updated => Ok(updated),
            ReviewMutationStatus.Forbidden => Forbid(),
            ReviewMutationStatus.Conflict => Problem(statusCode: 409, title: "The review changed. Refresh and try again."),
            _ => NotFound()
        };
    }

    [HttpDelete("reviews/{reviewId:int}")]
    public async Task<IActionResult> Delete(int reviewId, CancellationToken cancellationToken)
    {
        if (reviewId <= 0) return NotFound();
        var account = HttpContext.Features.Get<AuthenticatedJwtAccount>();
        if (account is null) return Unauthorized();
        var result = await reviews.DeleteAsync(reviewId, account, Request.Headers.IfMatch.FirstOrDefault(), cancellationToken);
        return result.Status switch
        {
            ReviewMutationStatus.Deleted => NoContent(),
            ReviewMutationStatus.Forbidden => Forbid(),
            ReviewMutationStatus.Conflict => Problem(statusCode: 409, title: "The review changed. Refresh and try again."),
            _ => NotFound()
        };
    }

    private async Task<bool> ValidateAsync(ReviewWriteRequest request, CancellationToken cancellationToken)
    {
        var validation = await writeValidator.ValidateAsync(request, cancellationToken);
        foreach (var error in validation.Errors) ModelState.AddModelError(error.PropertyName, error.ErrorMessage);
        return validation.IsValid;
    }

    private void SetETag(string value)
    {
        if (!string.IsNullOrWhiteSpace(value)) Response.Headers.ETag = value;
    }
}
