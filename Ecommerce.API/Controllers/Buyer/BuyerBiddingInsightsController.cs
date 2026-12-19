using Ecommerce_Backend.Application.DTOs.Bidding;
using Ecommerce_Backend.Application.Services.Implementations.Bidding;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Domain.Constants;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Ecommerce_Backend.Controllers.Buyer;

/// <summary>Read-only Buyer views of an owned bidding request (lifecycle, timeline, ranking, award).</summary>
[ApiController]
[Authorize(Roles = UserRoles.Buyer)]
[Route("api/buyer/bidding/requests/v2/{id:long}")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class BuyerBiddingInsightsController(BiddingInsightsService insights) : ControllerBase
{
    [HttpGet("lifecycle")]
    public Task<ActionResult<BuyerBiddingLifecycleResponse>> Lifecycle(long id, CancellationToken ct) =>
        Run(userId => insights.LifecycleAsync(userId, id, ct));

    [HttpGet("timeline")]
    public Task<ActionResult<BiddingTimelineResponse>> Timeline(
        long id, [FromQuery] int page = 1, [FromQuery] int pageSize = 25, CancellationToken ct = default) =>
        Run(userId => insights.BuyerTimelineAsync(userId, id, page, pageSize, ct));

    [HttpGet("ranking")]
    public Task<ActionResult<BuyerBiddingRankingResponse>> Ranking(long id,
        [FromQuery] decimal priceWeight = 60, [FromQuery] decimal warrantyWeight = 25,
        [FromQuery] decimal deliveryWeight = 15, [FromQuery] int resultLimit = 25, CancellationToken ct = default) =>
        Run(userId => insights.RankingAsync(userId, id, priceWeight, warrantyWeight, deliveryWeight, resultLimit, ct));

    [HttpGet("orders")]
    public Task<ActionResult<BuyerGeneratedOrdersResponse>> Orders(long id, CancellationToken ct) =>
        Run(userId => insights.GeneratedOrdersAsync(userId, id, ct));

    [HttpGet("award-eligible-bids")]
    public Task<ActionResult<BuyerAwardEligibilityResponse>> AwardEligibility(
        long id, [FromQuery] int page = 1, [FromQuery] int pageSize = 25, CancellationToken ct = default) =>
        Run(userId => insights.AwardEligibilityAsync(userId, id, page, pageSize, ct));

    [HttpGet("split-basket-recommendation")]
    public Task<ActionResult<BuyerSplitBasketResponse>> SplitBasket(long id,
        [FromQuery] decimal priceWeight = 60, [FromQuery] decimal warrantyWeight = 25,
        [FromQuery] decimal deliveryWeight = 15, CancellationToken ct = default) =>
        Run(userId => insights.SplitBasketAsync(userId, id, priceWeight, warrantyWeight, deliveryWeight, ct));

    [HttpGet("comparison")]
    public Task<ActionResult<BuyerOfferComparisonV2Response>> Comparison(
        long id, [FromQuery] int page = 1, [FromQuery] int pageSize = 25, CancellationToken ct = default) =>
        Run(userId => insights.ComparisonAsync(userId, id, page, pageSize, ct));

    [HttpGet("award")]
    public Task<ActionResult<BuyerBiddingAwardV2Response>> Award(long id, CancellationToken ct) =>
        Run(userId => insights.AwardAsync(userId, id, ct));

    private async Task<ActionResult<T>> Run<T>(Func<Guid, Task<InsightResult<T>>> operation)
    {
        var account = HttpContext.Features.Get<AuthenticatedJwtAccount>();
        if (account is null || account.UserId == Guid.Empty) return Challenge();
        var result = await operation(account.UserId);
        return result.Outcome switch
        {
            InsightOutcome.Success => Ok(result.Value),
            InsightOutcome.BuyerIneligible => Forbid(),
            InsightOutcome.OffersSealed => Conflict(new ProblemDetails
            {
                Status = StatusCodes.Status409Conflict,
                Title = "Offers are sealed.",
                Detail = result.Error
            }),
            InsightOutcome.Invalid => ValidationProblem(detail: result.Error),
            _ => NotFound()
        };
    }
}
