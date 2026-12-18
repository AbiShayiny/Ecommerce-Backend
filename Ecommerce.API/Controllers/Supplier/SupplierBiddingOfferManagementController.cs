using Ecommerce_Backend.Application.DTOs.Bidding;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Bidding;
using Ecommerce_Backend.Domain.Constants;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Ecommerce_Backend.Controllers.Supplier;

[ApiController]
[Authorize(Roles = UserRoles.Supplier)]
[Route("api/supplier/bidding/offers")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class SupplierBiddingOfferManagementController(IBiddingOfferService offers) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<SupplierBiddingOffersPage>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<SupplierBiddingOffersPage>> List(
        [FromQuery] SupplierBiddingOffersQuery query, CancellationToken cancellationToken)
    {
        var account = CurrentAccount();
        if (account is null) return Challenge();
        var result = await offers.ListOwnAsync(account.UserId, query, cancellationToken);
        return result is null ? Forbid() : Ok(result);
    }

    [HttpGet("{id:long}")]
    [ProducesResponseType<SupplierBiddingOfferDetail>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<SupplierBiddingOfferDetail>> Get(
        long id, CancellationToken cancellationToken)
    {
        var account = CurrentAccount();
        if (account is null) return Challenge();
        var result = await offers.GetOwnAsync(account.UserId, id, cancellationToken);
        return result is null ? NotFound() : Ok(result);
    }

    [HttpPut("{id:long}")]
    [ProducesResponseType<SupplierBiddingOfferDetail>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<SupplierBiddingOfferDetail>> Update(
        long id, [FromBody] UpdateBiddingOfferRequest request, CancellationToken cancellationToken)
    {
        var account = CurrentAccount();
        if (account is null) return Challenge();
        var result = await offers.UpdateOwnAsync(account.UserId, id, request, cancellationToken);
        return result.Outcome switch
        {
            BiddingOfferMutationOutcome.Updated => Ok(result.Offer),
            BiddingOfferMutationOutcome.SupplierIneligible => Forbid(),
            BiddingOfferMutationOutcome.OfferNotFound => NotFound(),
            BiddingOfferMutationOutcome.OpportunityNotOpen => ConflictProblem("The bidding opportunity is no longer open."),
            BiddingOfferMutationOutcome.InvalidState => ConflictProblem("Only a submitted offer can be revised."),
            BiddingOfferMutationOutcome.ConcurrencyConflict => ConflictProblem("The offer changed; reload it before retrying."),
            BiddingOfferMutationOutcome.InvalidItems => Problem(statusCode: 400, title: "One or more selected items are unavailable to this Supplier."),
            BiddingOfferMutationOutcome.InvalidOffer => Problem(statusCode: 400, title: "The offer is invalid."),
            _ => Problem(statusCode: 500)
        };
    }

    [HttpPost("{id:long}/withdraw")]
    [ProducesResponseType<SupplierBiddingOfferDetail>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<SupplierBiddingOfferDetail>> Withdraw(
        long id, [FromBody] WithdrawBiddingOfferRequest request, CancellationToken cancellationToken)
    {
        var account = CurrentAccount();
        if (account is null) return Challenge();
        var result = await offers.WithdrawOwnAsync(account.UserId, id, request, cancellationToken);
        return result.Outcome switch
        {
            BiddingOfferMutationOutcome.Withdrawn => Ok(result.Offer),
            BiddingOfferMutationOutcome.SupplierIneligible => Forbid(),
            BiddingOfferMutationOutcome.OfferNotFound => NotFound(),
            BiddingOfferMutationOutcome.OpportunityNotOpen => ConflictProblem("The bidding opportunity is no longer open."),
            BiddingOfferMutationOutcome.InvalidState => ConflictProblem("Only a submitted offer can be withdrawn."),
            BiddingOfferMutationOutcome.ConcurrencyConflict => ConflictProblem("The offer changed; reload it before retrying."),
            BiddingOfferMutationOutcome.InvalidOffer => Problem(statusCode: 400, title: "The withdrawal request is invalid."),
            _ => Problem(statusCode: 500)
        };
    }

    private AuthenticatedJwtAccount? CurrentAccount()
    {
        var account = HttpContext.Features.Get<AuthenticatedJwtAccount>();
        return account is null || account.UserId == Guid.Empty ? null : account;
    }

    private ConflictObjectResult ConflictProblem(string detail) => Conflict(new ProblemDetails
    {
        Status = StatusCodes.Status409Conflict,
        Title = "Offer mutation conflict.",
        Detail = detail
    });
}
