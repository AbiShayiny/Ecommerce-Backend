using Ecommerce_Backend.Application.DTOs.Bidding;
using Ecommerce_Backend.Application.Services.Implementations.Bidding;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Domain.Constants;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Ecommerce_Backend.Controllers.Supplier;

[ApiController]
[Authorize(Roles = UserRoles.Supplier)]
[Route("api/supplier/bidding")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[RequestSizeLimit(1_048_576)]
[ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
[ProducesResponseType(StatusCodes.Status403Forbidden)]
public sealed class SupplierBiddingController(SupplierBidService service) : ControllerBase
{
    [HttpGet("requests")]
    [ProducesResponseType<SupplierBiddingPage<SupplierRequestSummary>>(StatusCodes.Status200OK)]
    public Task<ActionResult<SupplierBiddingPage<SupplierRequestSummary>>> ListRequests(
        [FromQuery] SupplierBiddingQuery query, CancellationToken ct) =>
        WithSupplier<SupplierBiddingPage<SupplierRequestSummary>>(async (supplier, _) =>
        {
            if (query.Status.HasValue)
                return Invalid(nameof(query.Status), "Request discovery only returns open requests.");
            return Ok(await service.ListRequestsAsync(supplier, query, ct));
        }, ct);

    [HttpGet("requests/v2")]
    [ProducesResponseType<SupplierBiddingPage<SupplierRequestSummaryV2>>(StatusCodes.Status200OK)]
    public Task<ActionResult<SupplierBiddingPage<SupplierRequestSummaryV2>>> ListRequestsV2(
        [FromQuery] SupplierBiddingQuery query, CancellationToken ct) =>
        WithSupplier<SupplierBiddingPage<SupplierRequestSummaryV2>>(async (supplier, _) =>
        {
            if (query.Status.HasValue) return Invalid(nameof(query.Status), "Request discovery only returns open requests.");
            var page = await service.ListRequestsAsync(supplier, query, ct);
            return Ok(new SupplierBiddingPage<SupplierRequestSummaryV2>(page.Items.Select(item => new SupplierRequestSummaryV2(
                item.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), item.Title, item.StartAtUtc,
                item.EndAtUtc, item.ItemCount, item.ApplicableItemCount)).ToArray(), page.Page, page.PageSize, page.TotalCount));
        }, ct);

    [HttpGet("requests/{id:long}")]
    [ProducesResponseType<SupplierRequestDetail>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public Task<ActionResult<SupplierRequestDetail>> GetRequest(long id, CancellationToken ct) =>
        WithSupplier<SupplierRequestDetail>(async (supplier, _) =>
        {
            if (id <= 0)
                return Invalid(nameof(id), "Supply a positive ID.");
            var request = await service.GetRequestAsync(supplier, id, ct);
            return request is null ? NotFound() : Ok(request);
        }, ct);

    [HttpGet("requests/v2/{id:long}")]
    [ProducesResponseType<SupplierRequestDetailV2>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public Task<ActionResult<SupplierRequestDetailV2>> GetRequestV2(long id, CancellationToken ct) =>
        WithSupplier<SupplierRequestDetailV2>(async (supplier, _) =>
        {
            if (id <= 0) return Invalid(nameof(id), "Supply a positive ID.");
            var request = await service.GetRequestAsync(supplier, id, ct);
            return request is null ? NotFound() : Ok(SupplierRequestDetailV2.From(request));
        }, ct);

    [HttpPost("requests/{id:long}/bids")]
    [ProducesResponseType<SupplierBidResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public Task<ActionResult<SupplierBidResponse>> Submit(long id, SaveSupplierBid input, CancellationToken ct) =>
        WithSupplier<SupplierBidResponse>(async (supplier, account) =>
        {
            if (id <= 0)
                return Invalid(nameof(id), "Supply a positive ID.");
            var result = await service.SubmitAsync(supplier, id, input, User, account, ct);
            return result.Bid is { } bid ? CreatedAtAction(nameof(GetRequest), new { id }, bid) : Failure(result);
        }, ct);

    [HttpPost("requests/v2/{id:long}/bids")]
    [ProducesResponseType<SupplierBidResponseV2>(StatusCodes.Status201Created)]
    public Task<ActionResult<SupplierBidResponseV2>> SubmitV2(long id, SaveSupplierBidV2 input, CancellationToken ct) =>
        WithSupplier<SupplierBidResponseV2>(async (supplier, account) =>
        {
            if (id <= 0) return Invalid(nameof(id), "Supply a positive ID.");
            var result = await service.SubmitAsync(supplier, id, input.ToLegacy(), User, account, ct);
            return result.Bid is { } bid
                ? CreatedAtAction(nameof(GetBidV2), new { id = bid.Id }, SupplierBidResponseV2.From(bid))
                : Failure(result);
        }, ct);

    [HttpPut("bids/{id:long}")]
    [ProducesResponseType<SupplierBidResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public Task<ActionResult<SupplierBidResponse>> Revise(long id, SaveSupplierBid input, CancellationToken ct) =>
        Change(id, input.RowVersion, (supplier, account) => service.ReviseAsync(supplier, id, input, User, account, ct), ct);

    [HttpPut("bids/v2/{id:long}")]
    [ProducesResponseType<SupplierBidResponseV2>(StatusCodes.Status200OK)]
    public Task<ActionResult<SupplierBidResponseV2>> ReviseV2(long id, SaveSupplierBidV2 input, CancellationToken ct) =>
        ChangeV2(id, input.RowVersion,
            (supplier, account) => service.ReviseAsync(supplier, id, input.ToLegacy(), User, account, ct), ct);

    [HttpPost("bids/{id:long}/withdraw")]
    [ProducesResponseType<SupplierBidResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public Task<ActionResult<SupplierBidResponse>> Withdraw(long id, WithdrawSupplierBid input, CancellationToken ct) =>
        Change(id, input.RowVersion, (supplier, account) => service.WithdrawAsync(supplier, id, input, User, account, ct), ct);

    [HttpPost("bids/v2/{id:long}/withdraw")]
    [ProducesResponseType<SupplierBidResponseV2>(StatusCodes.Status200OK)]
    public Task<ActionResult<SupplierBidResponseV2>> WithdrawV2(long id, WithdrawSupplierBid input, CancellationToken ct) =>
        ChangeV2(id, input.RowVersion, (supplier, account) => service.WithdrawAsync(supplier, id, input, User, account, ct), ct);

    [HttpGet("bids")]
    [ProducesResponseType<SupplierBiddingPage<SupplierBidResponse>>(StatusCodes.Status200OK)]
    public Task<ActionResult<SupplierBiddingPage<SupplierBidResponse>>> ListOwn(
        [FromQuery] SupplierBiddingQuery query, CancellationToken ct) =>
        WithSupplier<SupplierBiddingPage<SupplierBidResponse>>(async (supplier, _) =>
        {
            if (query.CategoryId.HasValue)
                return Invalid(nameof(query.CategoryId), "Category filtering is available for request discovery.");
            return Ok(await service.ListOwnAsync(supplier, query, ct));
        }, ct);

    [HttpGet("bids/v2")]
    [ProducesResponseType<SupplierBiddingPage<SupplierBidResponseV2>>(StatusCodes.Status200OK)]
    public Task<ActionResult<SupplierBiddingPage<SupplierBidResponseV2>>> ListOwnV2(
        [FromQuery] SupplierBiddingQuery query, CancellationToken ct) =>
        WithSupplier<SupplierBiddingPage<SupplierBidResponseV2>>(async (supplier, _) =>
        {
            if (query.CategoryId.HasValue) return Invalid(nameof(query.CategoryId), "Category filtering is available for request discovery.");
            var page = await service.ListOwnAsync(supplier, query, ct);
            return Ok(new SupplierBiddingPage<SupplierBidResponseV2>(page.Items.Select(SupplierBidResponseV2.From).ToArray(),
                page.Page, page.PageSize, page.TotalCount));
        }, ct);

    [HttpGet("bids/v2/{id:long}")]
    [ProducesResponseType<SupplierBidResponseV2>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public Task<ActionResult<SupplierBidResponseV2>> GetBidV2(long id, CancellationToken ct) =>
        WithSupplier<SupplierBidResponseV2>(async (supplier, _) =>
        {
            if (id <= 0) return Invalid(nameof(id), "Supply a positive ID.");
            var bid = await service.GetOwnBidAsync(supplier, id, ct);
            return bid is null ? NotFound() : Ok(SupplierBidResponseV2.From(bid));
        }, ct);

    [HttpGet("bids/v2/{id:long}/ranking-feedback")]
    [ProducesResponseType<SupplierRankingFeedbackResponseV2>(StatusCodes.Status200OK)]
    public Task<ActionResult<SupplierRankingFeedbackResponseV2>> GetRankingFeedbackV2(long id, CancellationToken ct) =>
        WithSupplier<SupplierRankingFeedbackResponseV2>(async (supplier, account) =>
        {
            if (id <= 0) return Invalid(nameof(id), "Supply a positive ID.");
            if (Request.Query.Count != 0) return Invalid("query", "Ranking feedback accepts no query parameters.");
            var result = await service.GetRankingFeedbackAsync(supplier, id, User, account, ct);
            return result.Feedback is { } feedback ? Ok(SupplierRankingFeedbackResponseV2.From(feedback))
                : Failure(new(result.Outcome, Error: result.Error));
        }, ct);

    [HttpGet("bids/{id:long}/ranking-feedback")]
    [ProducesResponseType<SupplierRankingFeedbackResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public Task<ActionResult<SupplierRankingFeedbackResponse>> GetRankingFeedback(long id, CancellationToken ct) =>
        WithSupplier<SupplierRankingFeedbackResponse>(async (supplier, account) =>
        {
            if (id <= 0)
                return Invalid(nameof(id), "Supply a positive ID.");
            if (Request.Query.Count != 0)
                return Invalid("query", "Ranking feedback uses fixed platform settings and accepts no query parameters.");

            var result = await service.GetRankingFeedbackAsync(supplier, id, User, account, ct);
            return result.Feedback is { } feedback
                ? Ok(feedback)
                : Failure(new(result.Outcome, Error: result.Error));
        }, ct);

    private Task<ActionResult<SupplierBidResponse>> Change(long id, byte[]? version,
        Func<int, AuthenticatedJwtAccount, Task<SupplierBidResult>> change, CancellationToken ct) =>
        WithSupplier<SupplierBidResponse>(async (supplier, account) =>
        {
            if (id <= 0)
                return Invalid(nameof(id), "Supply a positive ID.");
            if (version is not { Length: 8 })
                return Invalid("rowVersion", "Supply the current base64 row version.");

            var result = await change(supplier, account);
            return result.Bid is { } bid ? Ok(bid) : Failure(result);
        }, ct);

    private Task<ActionResult<SupplierBidResponseV2>> ChangeV2(long id, byte[]? version,
        Func<int, AuthenticatedJwtAccount, Task<SupplierBidResult>> change, CancellationToken ct) =>
        WithSupplier<SupplierBidResponseV2>(async (supplier, account) =>
        {
            if (id <= 0) return Invalid(nameof(id), "Supply a positive ID.");
            if (version is not { Length: 8 }) return Invalid("rowVersion", "Supply the current base64 row version.");
            var result = await change(supplier, account);
            return result.Bid is { } bid ? Ok(SupplierBidResponseV2.From(bid)) : Failure(result);
        }, ct);

    private async Task<ActionResult<T>> WithSupplier<T>(Func<int, AuthenticatedJwtAccount, Task<ActionResult<T>>> action,
        CancellationToken ct)
    {
        var account = HttpContext.Features.Get<AuthenticatedJwtAccount>();
        if (account is null || account.UserId == Guid.Empty)
            return Challenge();

        var id = await service.ResolveSupplierAsync(User, ct);
        return id.HasValue ? await action(id.Value, account) : Forbid();
    }

    private ActionResult Failure(SupplierBidResult result) => result.Outcome switch
    {
        SupplierBidOutcome.Missing => NotFound(),
        SupplierBidOutcome.Ineligible => Forbid(),
        SupplierBidOutcome.Invalid => Invalid("quotation", result.Error!),
        SupplierBidOutcome.Conflict => Problem(statusCode: StatusCodes.Status409Conflict, title: result.Error),
        _ => throw new InvalidOperationException("Unexpected quotation outcome.")
    };

    private ActionResult Invalid(string key, string message)
    {
        ModelState.AddModelError(key, message);
        return ValidationProblem(ModelState);
    }
}
