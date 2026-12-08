using Ecommerce_Backend.Application.DTOs.Bidding;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Bidding;
using Ecommerce_Backend.Domain.Constants;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Ecommerce_Backend.Controllers.Buyer;

[ApiController]
[Authorize(Roles = UserRoles.Buyer)]
[Route("api/buyer/bidding/requests")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class BuyerBiddingAwardsController(IBiddingAwardService awards) : ControllerBase
{
    [HttpPost("{id:long}/award")]
    [ProducesResponseType<BiddingAwardResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<BiddingAwardResponse>> Create(long id,
        [FromBody] CreateBiddingAwardRequest input, CancellationToken cancellationToken)
    {
        var account = HttpContext.Features.Get<AuthenticatedJwtAccount>();
        if (account is null || account.UserId == Guid.Empty) return Challenge();
        var result = await awards.CreateAsync(account.UserId, id, input, cancellationToken);
        return result.Outcome switch
        {
            BiddingAwardOutcome.Success => CreatedAtAction(nameof(Get), new { id }, result.Award),
            BiddingAwardOutcome.BuyerIneligible => Forbid(),
            BiddingAwardOutcome.NotFound => NotFound(),
            BiddingAwardOutcome.Invalid => BadRequest(new ProblemDetails
            { Status = 400, Title = "Invalid award selection.", Detail = result.Error }),
            _ => Conflict(new ProblemDetails
            { Status = 409, Title = "Award cannot be finalized.", Detail = result.Error })
        };
    }

    [HttpGet("{id:long}/award")]
    [ProducesResponseType<BiddingAwardResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<BiddingAwardResponse>> Get(long id, CancellationToken cancellationToken)
    {
        var account = HttpContext.Features.Get<AuthenticatedJwtAccount>();
        if (account is null || account.UserId == Guid.Empty) return Challenge();
        var result = await awards.GetAsync(account.UserId, id, cancellationToken);
        return result.Outcome == BiddingAwardOutcome.Success ? Ok(result.Award) : NotFound();
    }
}
