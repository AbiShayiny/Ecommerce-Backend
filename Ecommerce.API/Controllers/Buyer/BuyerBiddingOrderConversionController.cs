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
public sealed class BuyerBiddingOrderConversionController(IBiddingOrderConversionService conversions)
    : ControllerBase
{
    [HttpPost("{id:long}/award/order")]
    [ProducesResponseType<BiddingOrderConversionResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<BiddingOrderConversionResponse>> Convert(long id,
        [FromBody] ConvertBiddingAwardToOrdersRequest input,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        CancellationToken cancellationToken)
    {
        var account = HttpContext.Features.Get<AuthenticatedJwtAccount>();
        if (account is null || account.UserId == Guid.Empty) return Challenge();
        if (Request.Headers["Idempotency-Key"].Count != 1 ||
            !Guid.TryParseExact(idempotencyKey, "D", out var key) || key == Guid.Empty)
            return Problem(statusCode: 400, title: "Supply one non-empty UUID as Idempotency-Key.");
        var result = await conversions.ConvertAsync(account.UserId, key, id, input, cancellationToken);
        return result.Outcome switch
        {
            BiddingOrderConversionOutcome.Success => Ok(result.Response),
            BiddingOrderConversionOutcome.BuyerIneligible => Forbid(),
            BiddingOrderConversionOutcome.NotFound => NotFound(),
            BiddingOrderConversionOutcome.Invalid => BadRequest(new ProblemDetails
            { Status = 400, Title = "Invalid conversion request.", Detail = result.Error }),
            _ => Conflict(new ProblemDetails
            { Status = 409, Title = "The award cannot be converted.", Detail = result.Error })
        };
    }

    [HttpGet("/api/buyer/bidding/operations/{key:guid}")]
    [ProducesResponseType<BiddingConversionOperationStatus>(StatusCodes.Status200OK)]
    public async Task<ActionResult<BiddingConversionOperationStatus>> GetOperation(Guid key,
        CancellationToken cancellationToken)
    {
        var account = HttpContext.Features.Get<AuthenticatedJwtAccount>();
        if (account is null || account.UserId == Guid.Empty) return Challenge();
        return Ok(await conversions.GetOperationAsync(account.UserId, key, cancellationToken));
    }
}
