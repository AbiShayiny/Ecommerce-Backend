using Ecommerce_Backend.Application.DTOs.Bidding;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Bidding;
using Ecommerce_Backend.Domain.Constants;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Ecommerce_Backend.Controllers.Supplier;

[ApiController]
[Authorize(Roles = UserRoles.Supplier)]
[Route("api/supplier/bidding/opportunities")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class SupplierBiddingOffersController(IBiddingOfferService offers) : ControllerBase
{
    [HttpPost("{id:long}/offers")]
    [ProducesResponseType<BiddingOfferResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<BiddingOfferResponse>> Submit(
        long id, [FromBody] SubmitBiddingOfferRequest request,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey, CancellationToken cancellationToken)
    {
        if (Request.Headers["Idempotency-Key"].Count != 1 ||
            !Guid.TryParseExact(idempotencyKey, "D", out var key) || key == Guid.Empty)
            return Problem(statusCode: StatusCodes.Status400BadRequest,
                title: "Supply one non-empty UUID as Idempotency-Key.");
        var account = HttpContext.Features.Get<AuthenticatedJwtAccount>();
        if (account is null || account.UserId == Guid.Empty)
        {
            return Challenge();
        }

        if (id <= 0)
        {
            return NotFound();
        }

        var result = await offers.SubmitAsync(account.UserId, id, request, cancellationToken, key);
        return result.Outcome switch
        {
            BiddingOfferSubmissionOutcome.Created => StatusCode(
                StatusCodes.Status201Created, result.Offer),
            BiddingOfferSubmissionOutcome.SupplierIneligible => Forbid(),
            BiddingOfferSubmissionOutcome.OpportunityNotFound => NotFound(),
            BiddingOfferSubmissionOutcome.OpportunityNotOpen => ConflictProblem(
                "The bidding opportunity is no longer open."),
            BiddingOfferSubmissionOutcome.InvalidItems => Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "One or more selected items are unavailable to this Supplier."),
            BiddingOfferSubmissionOutcome.Duplicate => ConflictProblem(
                "An offer has already been submitted for this opportunity."),
            BiddingOfferSubmissionOutcome.CurrencyUnavailable => Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "Offer submission is temporarily unavailable."),
            BiddingOfferSubmissionOutcome.InvalidOffer => Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "The offer is invalid."),
            BiddingOfferSubmissionOutcome.IdempotencyConflict => ConflictProblem(
                "The idempotency key was used with a different offer submission."),
            _ => Problem(statusCode: StatusCodes.Status500InternalServerError)
        };
    }

    [HttpGet("/api/supplier/bidding/operations/offers/{key:guid}")]
    [ProducesResponseType<SupplierOfferOperationStatus>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<SupplierOfferOperationStatus>> GetSubmitOperation(Guid key,
        CancellationToken cancellationToken)
    {
        var account = HttpContext.Features.Get<AuthenticatedJwtAccount>();
        if (account is null || account.UserId == Guid.Empty) return Challenge();
        return Ok(await offers.GetSubmitOperationAsync(account.UserId, key, cancellationToken));
    }

    private ConflictObjectResult ConflictProblem(string detail) =>
        Conflict(new ProblemDetails
        {
            Status = StatusCodes.Status409Conflict,
            Title = "Offer submission conflict.",
            Detail = detail
        });
}
