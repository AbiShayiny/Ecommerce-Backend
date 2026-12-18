using Ecommerce_Backend.Application.DTOs.Bidding;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Bidding;
using Ecommerce_Backend.Domain.Constants;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Ecommerce_Backend.Controllers.Buyer;

[ApiController]
[Authorize(Roles = UserRoles.Buyer)]
[Route("api/buyer/bidding/requests/{id:long}/offers")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class BuyerBiddingOffersController(IBuyerBiddingOfferReadService offers) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<BuyerReceivedOffersPage>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public Task<ActionResult<BuyerReceivedOffersPage>> List(
        long id, [FromQuery] BuyerBiddingOffersQuery query, CancellationToken cancellationToken) =>
        WithBuyer<BuyerReceivedOffersPage>(async userId =>
        {
            var result = await offers.ListAsync(userId, id, query, cancellationToken);
            return result.Outcome switch
            {
                BuyerOfferReadOutcome.Success => Ok(result.Page),
                BuyerOfferReadOutcome.BuyerIneligible => Forbid(),
                BuyerOfferReadOutcome.RequestNotClosed => PolicyConflict(),
                _ => NotFound()
            };
        });

    [HttpGet("{offerId:long}")]
    [ProducesResponseType<BuyerReceivedOfferDetail>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public Task<ActionResult<BuyerReceivedOfferDetail>> Get(
        long id, long offerId, CancellationToken cancellationToken) =>
        WithBuyer<BuyerReceivedOfferDetail>(async userId =>
        {
            var result = await offers.GetAsync(userId, id, offerId, cancellationToken);
            return result.Outcome switch
            {
                BuyerOfferReadOutcome.Success => Ok(result.Detail),
                BuyerOfferReadOutcome.BuyerIneligible => Forbid(),
                BuyerOfferReadOutcome.RequestNotClosed => PolicyConflict(),
                _ => NotFound()
            };
        });

    [HttpGet("compare")]
    [ProducesResponseType<BuyerBiddingOfferComparison>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public Task<ActionResult<BuyerBiddingOfferComparison>> Compare(
        long id, CancellationToken cancellationToken) =>
        WithBuyer<BuyerBiddingOfferComparison>(async userId =>
        {
            var result = await offers.CompareAsync(userId, id, cancellationToken);
            return result.Outcome switch
            {
                BuyerOfferReadOutcome.Success => Ok(result.Comparison),
                BuyerOfferReadOutcome.BuyerIneligible => Forbid(),
                BuyerOfferReadOutcome.RequestNotClosed => PolicyConflict(),
                _ => NotFound()
            };
        });

    private async Task<ActionResult<T>> WithBuyer<T>(Func<Guid, Task<ActionResult<T>>> operation)
    {
        var account = HttpContext.Features.Get<AuthenticatedJwtAccount>();
        if (account is null || account.UserId == Guid.Empty) return Challenge();
        return await operation(account.UserId);
    }

    private ConflictObjectResult PolicyConflict() => Conflict(new ProblemDetails
    {
        Status = StatusCodes.Status409Conflict,
        Title = "Offer visibility is limited to closed requests.",
        Detail = "Offers are not available until the bidding request is closed."
    });
}
