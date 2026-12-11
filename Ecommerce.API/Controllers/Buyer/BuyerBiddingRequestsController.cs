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
[RequestSizeLimit(1_048_576)]
public sealed class BuyerBiddingRequestsController(IBiddingRequestService requests) : ControllerBase
{
    [HttpPost]
    public Task<ActionResult<BiddingRequestResponse>> Create(SaveBiddingDraft draft, CancellationToken cancellationToken) =>
        WithBuyer<BiddingRequestResponse>(async buyerId =>
        {
            var result = await requests.CreateAsync(buyerId, draft, cancellationToken);
            return result.Request is { } created
                ? CreatedAtAction(nameof(Get), new { id = created.Id }, created)
                : Failure(result);
        }, cancellationToken);

    [HttpPost("v2")]
    public Task<ActionResult<BiddingRequestDetailV2>> CreateV2(SaveBiddingDraftV2 draft, CancellationToken cancellationToken) =>
        WithBuyer<BiddingRequestDetailV2>(async buyerId =>
        {
            var result = await requests.CreateAsync(buyerId, draft.ToLegacy(), cancellationToken);
            return result.Request is { } created
                ? CreatedAtAction(nameof(GetV2), new { id = created.Id }, BiddingRequestDetailV2.From(created))
                : Failure(result);
        }, cancellationToken);

    [HttpGet]
    public Task<ActionResult<BiddingRequestPage>> List([FromQuery] BiddingRequestQuery query, CancellationToken cancellationToken) =>
        WithBuyer<BiddingRequestPage>(async buyerId => Ok(await requests.ListAsync(buyerId, query, cancellationToken)),
            cancellationToken);

    [HttpGet("v2")]
    public Task<ActionResult<BiddingRequestPageV2>> ListV2([FromQuery] BiddingRequestQuery query, CancellationToken cancellationToken) =>
        WithBuyer<BiddingRequestPageV2>(async buyerId => Ok(BiddingRequestPageV2.From(
            await requests.ListAsync(buyerId, query, cancellationToken))), cancellationToken);

    [HttpGet("v2/{id:long}")]
    public Task<ActionResult<BiddingRequestDetailV2>> GetV2(long id, CancellationToken cancellationToken) =>
        WithBuyer<BiddingRequestDetailV2>(async buyerId =>
        {
            if (id <= 0) return Invalid(nameof(id), "The request ID must be positive.");
            var request = await requests.GetAsync(buyerId, id, cancellationToken);
            return request is null ? NotFound() : Ok(BiddingRequestDetailV2.From(request));
        }, cancellationToken);

    [HttpGet("{id:long}")]
    public Task<ActionResult<BiddingRequestResponse>> Get(long id, CancellationToken cancellationToken) =>
        WithBuyer<BiddingRequestResponse>(async buyerId =>
        {
            if (id <= 0)
                return Invalid(nameof(id), "The request ID must be positive.");

            var request = await requests.GetAsync(buyerId, id, cancellationToken);
            return request is null ? NotFound() : Ok(request);
        }, cancellationToken);

    [HttpGet("v2/{id:long}/timeline")]
    public Task<ActionResult<BiddingTimelineResponseV2>> TimelineV2(long id, [FromQuery] BiddingTimelineQuery query,
        CancellationToken cancellationToken) =>
        WithBuyer<BiddingTimelineResponseV2>(async buyerId =>
        {
            if (id <= 0) return Invalid(nameof(id), "The request ID must be positive.");
            var timeline = await requests.GetTimelineAsync(buyerId, id, query, cancellationToken);
            return timeline is null ? NotFound() : Ok(BiddingTimelineResponseV2.From(timeline));
        }, cancellationToken);

    [HttpGet("v2/{id:long}/lifecycle")]
    public Task<ActionResult<AdminBiddingLifecycleV2>> LifecycleV2(long id, CancellationToken cancellationToken) =>
        WithBuyer<AdminBiddingLifecycleV2>(async buyerId =>
        {
            if (id <= 0) return Invalid(nameof(id), "The request ID must be positive.");
            var lifecycle = await requests.GetLifecycleAsync(buyerId, id, cancellationToken);
            return lifecycle is null ? NotFound() : Ok(AdminBiddingLifecycleV2.From(lifecycle));
        }, cancellationToken);

    [HttpGet("{id:long}/timeline")]
    [ProducesResponseType<BiddingTimelineResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public Task<ActionResult<BiddingTimelineResponse>> Timeline(long id, [FromQuery] BiddingTimelineQuery query,
        CancellationToken cancellationToken) =>
        WithBuyer<BiddingTimelineResponse>(async buyerId =>
        {
            if (id <= 0)
                return Invalid(nameof(id), "The request ID must be positive.");

            var timeline = await requests.GetTimelineAsync(buyerId, id, query, cancellationToken);
            return timeline is null ? NotFound() : Ok(timeline);
        }, cancellationToken);

    [HttpGet("{id:long}/lifecycle")]
    [ProducesResponseType<BiddingLifecycleResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public Task<ActionResult<BiddingLifecycleResponse>> Lifecycle(long id, CancellationToken cancellationToken) =>
        WithBuyer<BiddingLifecycleResponse>(async buyerId =>
        {
            if (id <= 0)
                return Invalid(nameof(id), "The request ID must be positive.");

            var lifecycle = await requests.GetLifecycleAsync(buyerId, id, cancellationToken);
            return lifecycle is null ? NotFound() : Ok(lifecycle);
        }, cancellationToken);

    [HttpGet("{id:long}/comparison")]
    [ProducesResponseType<BiddingComparisonResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public Task<ActionResult<BiddingComparisonResponse>> Compare(long id, [FromQuery] BiddingComparisonQuery query,
        CancellationToken cancellationToken) =>
        WithBuyer<BiddingComparisonResponse>(async buyerId =>
        {
            if (id <= 0)
                return Invalid(nameof(id), "The request ID must be positive.");

            var result = await requests.CompareAsync(buyerId, id, query, cancellationToken);
            return result.Outcome switch
            {
                BiddingRequestOutcome.Success => Ok(result.Comparison),
                BiddingRequestOutcome.Missing => NotFound(),
                _ => Problem(statusCode: StatusCodes.Status409Conflict,
                    title: "Comparison is available for open and closed requests.")
            };
        }, cancellationToken);

    [HttpGet("v2/{id:long}/comparison")]
    [ProducesResponseType<BiddingComparisonResponseV2>(StatusCodes.Status200OK)]
    public Task<ActionResult<BiddingComparisonResponseV2>> CompareV2(long id, [FromQuery] BiddingComparisonQuery query,
        CancellationToken cancellationToken) =>
        WithBuyer<BiddingComparisonResponseV2>(async buyerId =>
        {
            if (id <= 0) return Invalid(nameof(id), "The request ID must be positive.");
            var result = await requests.CompareAsync(buyerId, id, query, cancellationToken);
            return result.Outcome switch
            {
                BiddingRequestOutcome.Success => Ok(BiddingComparisonResponseV2.From(result.Comparison!)),
                BiddingRequestOutcome.Missing => NotFound(),
                _ => Problem(statusCode: StatusCodes.Status409Conflict, title: "Comparison is available for open and closed requests.")
            };
        }, cancellationToken);

    [HttpGet("v2/{id:long}/ranking")]
    [ProducesResponseType<BiddingRankingResponseV2>(StatusCodes.Status200OK)]
    public Task<ActionResult<BiddingRankingResponseV2>> RankV2(long id, [FromQuery] BiddingRankingQuery query,
        CancellationToken cancellationToken) =>
        WithBuyer<BiddingRankingResponseV2>(async buyerId =>
        {
            if (id <= 0) return Invalid(nameof(id), "The request ID must be positive.");
            var result = await requests.RankAsync(buyerId, id, query, cancellationToken);
            return result.Outcome switch
            {
                BiddingRequestOutcome.Success => Ok(BiddingRankingResponseV2.From(result.Ranking!)),
                BiddingRequestOutcome.Missing => NotFound(),
                _ => Problem(statusCode: StatusCodes.Status409Conflict, title: "Ranking is available for open and closed requests.")
            };
        }, cancellationToken);

    [HttpGet("{id:long}/ranking")]
    [ProducesResponseType<BiddingRankingResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public Task<ActionResult<BiddingRankingResponse>> Rank(long id, [FromQuery] BiddingRankingQuery query,
        CancellationToken cancellationToken) =>
        WithBuyer<BiddingRankingResponse>(async buyerId =>
        {
            if (id <= 0)
                return Invalid(nameof(id), "The request ID must be positive.");

            var result = await requests.RankAsync(buyerId, id, query, cancellationToken);
            return result.Outcome switch
            {
                BiddingRequestOutcome.Success => Ok(result.Ranking),
                BiddingRequestOutcome.Missing => NotFound(),
                _ => Problem(statusCode: StatusCodes.Status409Conflict,
                    title: "Ranking is available for open and closed requests.")
            };
        }, cancellationToken);

    [HttpGet("v2/{id:long}/award-eligible-bids")]
    public Task<ActionResult<BiddingAwardEligibilityV2>> AwardEligibleBidsV2(long id,
        [FromQuery] BiddingAwardEligibilityQuery query, CancellationToken cancellationToken) =>
        WithBuyer<BiddingAwardEligibilityV2>(async buyerId =>
        {
            if (id <= 0) return Invalid(nameof(id), "The request ID must be positive.");
            var result = await requests.GetAwardEligibilityAsync(buyerId, id, query, cancellationToken);
            return result.Outcome switch
            {
                BiddingRequestOutcome.Success => Ok(BiddingAwardEligibilityV2.From(result.Eligibility!)),
                BiddingRequestOutcome.Missing => NotFound(),
                _ => Problem(statusCode: StatusCodes.Status409Conflict, title: "Award eligibility is available only after bidding closes and before the award deadline.")
            };
        }, cancellationToken);

    [HttpGet("{id}/award-eligible-bids")]
    [ProducesResponseType<BiddingAwardEligibilityResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public Task<ActionResult<BiddingAwardEligibilityResponse>> AwardEligibleBids(long id,
        [FromQuery] BiddingAwardEligibilityQuery query, CancellationToken cancellationToken) =>
        WithBuyer<BiddingAwardEligibilityResponse>(async buyerId =>
        {
            if (id <= 0)
                return Invalid(nameof(id), "The request ID must be positive.");

            var result = await requests.GetAwardEligibilityAsync(buyerId, id, query, cancellationToken);
            return result.Outcome switch
            {
                BiddingRequestOutcome.Success => Ok(result.Eligibility),
                BiddingRequestOutcome.Missing => NotFound(),
                _ => Problem(statusCode: StatusCodes.Status409Conflict,
                    title: "Award eligibility is available only after bidding closes and before the award deadline.")
            };
        }, cancellationToken);

    [HttpGet("v2/{id:long}/split-basket-recommendation")]
    public Task<ActionResult<BiddingSplitBasketV2>> SplitBasketRecommendationV2(long id,
        [FromQuery] BiddingRankingPreferences preferences, CancellationToken cancellationToken) =>
        WithBuyer<BiddingSplitBasketV2>(async buyerId =>
        {
            if (id <= 0) return Invalid(nameof(id), "The request ID must be positive.");
            var result = await requests.GetSplitBasketRecommendationAsync(buyerId, id, preferences, cancellationToken);
            return result.Outcome switch
            {
                BiddingRequestOutcome.Success => Ok(BiddingSplitBasketV2.From(result.Recommendation!)),
                BiddingRequestOutcome.Missing => NotFound(),
                _ => Problem(statusCode: StatusCodes.Status409Conflict, title: "The request changed or is outside its award selection window.")
            };
        }, cancellationToken);

    [HttpGet("{id}/split-basket-recommendation")]
    [ProducesResponseType<BiddingSplitBasketResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public Task<ActionResult<BiddingSplitBasketResponse>> SplitBasketRecommendation(long id,
        [FromQuery] BiddingRankingPreferences preferences, CancellationToken cancellationToken) =>
        WithBuyer<BiddingSplitBasketResponse>(async buyerId =>
        {
            if (id <= 0)
                return Invalid(nameof(id), "The request ID must be positive.");

            var result = await requests.GetSplitBasketRecommendationAsync(buyerId, id, preferences, cancellationToken);
            return result.Outcome switch
            {
                BiddingRequestOutcome.Success => Ok(result.Recommendation),
                BiddingRequestOutcome.Missing => NotFound(),
                _ => Problem(statusCode: StatusCodes.Status409Conflict,
                    title: "The request changed or is outside its award selection window.")
            };
        }, cancellationToken);

    [HttpPost("{id}/award")]
    [ProducesResponseType<BiddingAwardResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public Task<ActionResult<BiddingAwardResponse>> Award(long id, ConfirmBiddingAward input, CancellationToken cancellationToken) =>
        WithBuyer<BiddingAwardResponse>(async buyerId =>
        {
            if (id <= 0)
                return Invalid(nameof(id), "The request ID must be positive.");

            var result = await requests.AwardAsync(buyerId, id, input,
                HttpContext.Features.Get<AuthenticatedJwtAccount>()!, cancellationToken);
            return result.Award is { } award
                ? CreatedAtAction(nameof(GetAward), new { id }, award)
                : Failure(new(result.Outcome, Error: result.Error));
        }, cancellationToken);

    [HttpGet("{id}/award")]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public Task<ActionResult<BiddingAwardResponse>> GetAward(long id, CancellationToken cancellationToken) =>
        WithBuyer<BiddingAwardResponse>(async buyerId =>
        {
            if (id <= 0)
                return Invalid(nameof(id), "The request ID must be positive.");
            var award = await requests.GetAwardAsync(buyerId, id, cancellationToken);
            return award is null ? NotFound() : Ok(award);
        }, cancellationToken);

    [HttpGet("v2/{id:long}/award")]
    [ProducesResponseType<BiddingAwardResponseV2>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public Task<ActionResult<BiddingAwardResponseV2>> GetAwardV2(long id, CancellationToken cancellationToken) =>
        WithBuyer<BiddingAwardResponseV2>(async buyerId =>
        {
            if (id <= 0) return Invalid(nameof(id), "The request ID must be positive.");
            var award = await requests.GetAwardAsync(buyerId, id, cancellationToken);
            return award is null ? NotFound() : Ok(BiddingAwardResponseV2.From(award));
        }, cancellationToken);

    [HttpGet("v2/{id:long}/orders")]
    [ProducesResponseType<BiddingGeneratedOrdersV2>(StatusCodes.Status200OK)]
    public Task<ActionResult<BiddingGeneratedOrdersV2>> GetGeneratedOrdersV2(long id, CancellationToken cancellationToken) =>
        WithBuyer<BiddingGeneratedOrdersV2>(async buyerId =>
        {
            if (id <= 0) return Invalid(nameof(id), "The request ID must be positive.");
            var orders = await requests.GetAwardOrdersAsync(buyerId, HttpContext.Features.Get<AuthenticatedJwtAccount>()!.UserId,
                id, cancellationToken);
            return orders is null ? NotFound() : Ok(BiddingGeneratedOrdersV2.From(orders));
        }, cancellationToken);

    [HttpGet("{id}/orders")]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public Task<ActionResult<BiddingGeneratedOrders>> GetGeneratedOrders(long id, CancellationToken cancellationToken) =>
        WithBuyer<BiddingGeneratedOrders>(async buyerId =>
        {
            if (id <= 0)
                return Invalid(nameof(id), "The request ID must be positive.");
            var orders = await requests.GetAwardOrdersAsync(buyerId, HttpContext.Features.Get<AuthenticatedJwtAccount>()!.UserId,
                id, cancellationToken);
            return orders is null ? NotFound() : Ok(orders);
        }, cancellationToken);

    [HttpPut("{id:long}")]
    public Task<ActionResult<BiddingRequestResponse>> Edit(long id, SaveBiddingDraft draft, CancellationToken cancellationToken) =>
        Change(id, draft.RowVersion, buyerId => requests.EditAsync(buyerId, id, draft, cancellationToken), cancellationToken);

    [HttpPut("v2/{id:long}")]
    public Task<ActionResult<BiddingRequestDetailV2>> EditV2(long id, SaveBiddingDraftV2 draft, CancellationToken cancellationToken) =>
        ChangeV2(id, draft.RowVersion, buyerId => requests.EditAsync(buyerId, id, draft.ToLegacy(), cancellationToken), cancellationToken);

    [HttpDelete("{id:long}")]
    public async Task<IActionResult> Delete(long id, [FromQuery] string? rowVersion, CancellationToken cancellationToken)
    {
        var version = new byte[8];
        if (rowVersion is null || !Convert.TryFromBase64String(rowVersion, version, out var count) || count != version.Length)
            return Invalid(nameof(rowVersion), "Supply the current base64 row version.");

        var result = await Change(id, version, buyerId => requests.DeleteAsync(buyerId, id, version, cancellationToken),
            cancellationToken, noContent: true);
        return result.Result!;
    }

    [HttpDelete("v2/{id:long}")]
    public async Task<IActionResult> DeleteV2(long id, [FromQuery] string? rowVersion, CancellationToken cancellationToken)
    {
        var version = new byte[8];
        if (rowVersion is null || !Convert.TryFromBase64String(rowVersion, version, out var count) || count != version.Length)
            return Invalid(nameof(rowVersion), "Supply the current base64 row version.");
        var result = await ChangeV2(id, version, buyerId => requests.DeleteAsync(buyerId, id, version, cancellationToken), cancellationToken,
            noContent: true);
        return result.Result!;
    }

    [HttpPost("{id:long}/publish")]
    public Task<ActionResult<BiddingRequestResponse>> Publish(long id, PublishBiddingDraft input, CancellationToken cancellationToken) =>
        Change(id, input.RowVersion, buyerId => requests.PublishAsync(buyerId, id, input.OperationId, input.RowVersion!, cancellationToken),
            cancellationToken);

    [HttpPost("v2/{id:long}/publish")]
    public Task<ActionResult<BiddingRequestDetailV2>> PublishV2(long id, PublishBiddingDraft input, CancellationToken cancellationToken) =>
        ChangeV2(id, input.RowVersion, buyerId => requests.PublishAsync(buyerId, id, input.OperationId, input.RowVersion!, cancellationToken), cancellationToken);

    [HttpPost("{id:long}/extend")]
    [ProducesResponseType<BiddingExtensionResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public Task<ActionResult<BiddingExtensionResponse>> Extend(long id, ExtendBiddingRequest input,
        CancellationToken cancellationToken) =>
        WithBuyer<BiddingExtensionResponse>(async buyerId =>
        {
            if (id <= 0)
                return Invalid(nameof(id), "The request ID must be positive.");

            var result = await requests.ExtendAsync(buyerId, id, input, cancellationToken);
            return result.Extension is { } extension ? Ok(extension)
                : Failure(new(result.Outcome, Error: result.Error));
        }, cancellationToken);

    [HttpPost("v2/{id:long}/extend")]
    public Task<ActionResult<BiddingExtensionResponseV2>> ExtendV2(long id, ExtendBiddingRequest input,
        CancellationToken cancellationToken) =>
        WithBuyer<BiddingExtensionResponseV2>(async buyerId =>
        {
            if (id <= 0) return Invalid(nameof(id), "The request ID must be positive.");
            var result = await requests.ExtendAsync(buyerId, id, input, cancellationToken);
            return result.Extension is { } extension ? Ok(BiddingExtensionResponseV2.From(extension))
                : Failure(new(result.Outcome, Error: result.Error));
        }, cancellationToken);

    [HttpPost("{id:long}/cancel")]
    public Task<ActionResult<BiddingRequestResponse>> Cancel(long id, CancelBiddingRequest input, CancellationToken cancellationToken) =>
        Change(id, input.RowVersion, buyerId => requests.CancelAsync(buyerId, id, input.OperationId, input.RowVersion!, input.Reason, cancellationToken),
            cancellationToken);

    [HttpPost("v2/{id:long}/cancel")]
    public Task<ActionResult<BiddingRequestDetailV2>> CancelV2(long id, CancelBiddingRequest input, CancellationToken cancellationToken) =>
        ChangeV2(id, input.RowVersion, buyerId => requests.CancelAsync(buyerId, id, input.OperationId, input.RowVersion!, input.Reason, cancellationToken), cancellationToken);

    private Task<ActionResult<BiddingRequestResponse>> Change(long id, byte[]? rowVersion,
        Func<int, Task<BiddingRequestResult>> operation, CancellationToken cancellationToken, bool noContent = false) =>
        WithBuyer<BiddingRequestResponse>(async buyerId =>
        {
            if (id <= 0)
                return Invalid(nameof(id), "The request ID must be positive.");
            if (rowVersion is not { Length: 8 })
                return Invalid(nameof(rowVersion), "Supply the current base64 row version.");

            var result = await operation(buyerId);
            if (result.Outcome != BiddingRequestOutcome.Success)
                return Failure(result);

            return noContent ? NoContent() : Ok(result.Request);
        }, cancellationToken);

    private Task<ActionResult<BiddingRequestDetailV2>> ChangeV2(long id, byte[]? rowVersion,
        Func<int, Task<BiddingRequestResult>> operation, CancellationToken cancellationToken, bool noContent = false) =>
        WithBuyer<BiddingRequestDetailV2>(async buyerId =>
        {
            if (id <= 0) return Invalid(nameof(id), "The request ID must be positive.");
            if (rowVersion is not { Length: 8 }) return Invalid(nameof(rowVersion), "Supply the current base64 row version.");
            var result = await operation(buyerId);
            if (result.Outcome != BiddingRequestOutcome.Success) return Failure(result);
            return noContent ? NoContent() : Ok(BiddingRequestDetailV2.From(result.Request!));
        }, cancellationToken);

    private async Task<ActionResult<T>> WithBuyer<T>(Func<int, Task<ActionResult<T>>> operation,
        CancellationToken cancellationToken)
    {
        var account = HttpContext.Features.Get<AuthenticatedJwtAccount>();
        if (account is null || account.UserId == Guid.Empty)
            return Challenge();

        var buyerId = await requests.ResolveBuyerAsync(account.UserId, cancellationToken);
        return buyerId.HasValue ? await operation(buyerId.Value) : Forbid();
    }

    private ActionResult Failure(BiddingRequestResult result) => result.Outcome switch
    {
        BiddingRequestOutcome.Missing => NotFound(),
        BiddingRequestOutcome.Invalid => Invalid("request", result.Error!),
        BiddingRequestOutcome.Conflict => Problem(statusCode: StatusCodes.Status409Conflict, title: result.Error),
        _ => throw new InvalidOperationException("Unexpected bidding request outcome.")
    };

    private ActionResult Invalid(string field, string message)
    {
        ModelState.AddModelError(field, message);
        return ValidationProblem(ModelState);
    }
}
