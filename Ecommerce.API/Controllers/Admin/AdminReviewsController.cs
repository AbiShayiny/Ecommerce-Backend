using Ecommerce_Backend.Application.DTOs.Review;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Review;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Domain.Enums.Review;
using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Ecommerce_Backend.Controllers.Admin;

[ApiController]
[Authorize(Roles = UserRoles.Admin)]
[Route("api/admin/reviews")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class AdminReviewsController(
    IReviewService reviews,
    IValidator<AdminReviewListQuery> queryValidator,
    IValidator<AdminModerateReviewRequest> moderationValidator) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<AdminReviewsPageResponse>> List([FromQuery] AdminReviewListQuery query,
        CancellationToken cancellationToken)
    {
        var validation = await queryValidator.ValidateAsync(query, cancellationToken);
        foreach (var error in validation.Errors) ModelState.AddModelError(error.PropertyName, error.ErrorMessage);
        if (!ModelState.IsValid) return ValidationProblem(ModelState);
        return Ok(await reviews.ListAdminAsync(query, cancellationToken));
    }

    [HttpGet("{reviewId:int}")]
    public async Task<ActionResult<AdminReviewResponse>> Get(int reviewId, CancellationToken cancellationToken)
    {
        if (reviewId <= 0) return NotFound();
        var result = await reviews.GetAdminAsync(reviewId, cancellationToken);
        if (result is null) return NotFound();
        Response.Headers.ETag = result.ETag;
        return Ok(result);
    }

    [HttpPut("{reviewId:int}/moderation-status")]
    public async Task<ActionResult<AdminReviewResponse>> Moderate(int reviewId,
        [FromBody] AdminModerateReviewRequest request, CancellationToken cancellationToken)
    {
        if (reviewId <= 0) return NotFound();
        var validation = await moderationValidator.ValidateAsync(request, cancellationToken);
        foreach (var error in validation.Errors) ModelState.AddModelError(error.PropertyName, error.ErrorMessage);
        if (!ModelState.IsValid) return ValidationProblem(ModelState);
        var actor = HttpContext.Features.Get<AuthenticatedJwtAccount>();
        if (actor is null) return Unauthorized();
        var status = Enum.Parse<ReviewModerationStatus>(request.ModerationStatus!, true);
        var result = await reviews.ModerateAsync(reviewId, actor.UserId, status, request.Reason,
            request.ETag ?? Request.Headers.IfMatch.FirstOrDefault(), cancellationToken);
        if (result.Review is { } updatedReview) Response.Headers.ETag = updatedReview.ETag;
        return result.Status switch
        {
            ReviewModerationStatusResult.Updated when result.Review is { } updated => Ok(updated),
            ReviewModerationStatusResult.Conflict => Problem(statusCode: 409, title: "The review changed. Refresh and try again."),
            _ => NotFound()
        };
    }

    [HttpGet("{reviewId:int}/history")]
    public async Task<ActionResult<IReadOnlyList<ReviewModerationHistoryResponse>>> History(int reviewId,
        CancellationToken cancellationToken)
    {
        if (reviewId <= 0) return NotFound();
        if (await reviews.GetAdminAsync(reviewId, cancellationToken) is null) return NotFound();
        return Ok(await reviews.GetHistoryAsync(reviewId, cancellationToken));
    }
}
