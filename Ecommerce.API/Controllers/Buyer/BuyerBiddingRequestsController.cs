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
    public async Task<ActionResult<BiddingRequestResponse>> Create(SaveBiddingDraft draft,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey, CancellationToken cancellationToken)
    {
        if (Request.Headers["Idempotency-Key"].Count != 1 ||
            !Guid.TryParseExact(idempotencyKey, "D", out var key) || key == Guid.Empty)
            return Problem(statusCode: 400, title: "Supply one non-empty UUID as Idempotency-Key.");
        return await WithBuyer<BiddingRequestResponse>(async buyerId =>
        {
            var result = await requests.CreateAsync(buyerId, draft, cancellationToken, key);
            return result.Request is { } created
                ? CreatedAtAction(nameof(Get), new { id = created.Id }, created)
                : Failure(result);
        }, cancellationToken);
    }

    [HttpGet("/api/buyer/bidding/operations/requests/{key:guid}")]
    public Task<ActionResult<BiddingRequestOperationStatus>> GetCreateOperationStatus(Guid key, CancellationToken cancellationToken) =>
        WithBuyer<BiddingRequestOperationStatus>(async buyerId => Ok(await requests.GetOperationAsync(buyerId, key, cancellationToken)), cancellationToken);

    [HttpGet]
    public Task<ActionResult<BiddingRequestPage>> List([FromQuery] BiddingRequestQuery query, CancellationToken cancellationToken) =>
        WithBuyer<BiddingRequestPage>(async buyerId => Ok(await requests.ListAsync(buyerId, query, cancellationToken)),
            cancellationToken);

    [HttpGet("{id:long}")]
    public Task<ActionResult<BiddingRequestResponse>> Get(long id, CancellationToken cancellationToken) =>
        WithBuyer<BiddingRequestResponse>(async buyerId =>
        {
            if (id <= 0)
                return Invalid(nameof(id), "The request ID must be positive.");

            var request = await requests.GetAsync(buyerId, id, cancellationToken);
            return request is null ? NotFound() : Ok(request);
        }, cancellationToken);

    [HttpPut("{id:long}")]
    public Task<ActionResult<BiddingRequestResponse>> Edit(long id, SaveBiddingDraft draft,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey, CancellationToken cancellationToken)
    {
        if (Request.Headers["Idempotency-Key"].Count != 1 ||
            !Guid.TryParseExact(idempotencyKey, "D", out var key) || key == Guid.Empty)
            return Task.FromResult<ActionResult<BiddingRequestResponse>>(Problem(statusCode: 400, title: "Supply one non-empty UUID as Idempotency-Key."));
        return Change(id, draft.RowVersion, buyerId => requests.EditAsync(buyerId, id, draft, cancellationToken, key), cancellationToken);
    }

    [HttpDelete("{id:long}")]
    public async Task<IActionResult> Delete(long id, [FromQuery] string? rowVersion,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey, CancellationToken cancellationToken)
    {
        if (Request.Headers["Idempotency-Key"].Count != 1 ||
            !Guid.TryParseExact(idempotencyKey, "D", out var key) || key == Guid.Empty)
            return Problem(statusCode: 400, title: "Supply one non-empty UUID as Idempotency-Key.");
        var version = new byte[8];
        if (rowVersion is null || !Convert.TryFromBase64String(rowVersion, version, out var count) || count != version.Length)
            return Invalid(nameof(rowVersion), "Supply the current base64 row version.");

        var result = await Change(id, version, buyerId => requests.DeleteAsync(buyerId, id, version, cancellationToken, key),
            cancellationToken, noContent: true);
        return result.Result!;
    }

    [HttpPost("{id:long}/publish")]
    public Task<ActionResult<BiddingRequestResponse>> Publish(long id, PublishBiddingDraft input,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey, CancellationToken cancellationToken)
    {
        if (Request.Headers["Idempotency-Key"].Count != 1 ||
            !Guid.TryParseExact(idempotencyKey, "D", out var key) || key == Guid.Empty)
            return Task.FromResult<ActionResult<BiddingRequestResponse>>(Problem(statusCode: 400, title: "Supply one non-empty UUID as Idempotency-Key."));
        return Change(id, input.RowVersion, buyerId => requests.PublishAsync(buyerId, id, input.RowVersion!, cancellationToken, key), cancellationToken);
    }

    [HttpPost("{id:long}/cancel")]
    public Task<ActionResult<BiddingRequestResponse>> Cancel(long id, CancelBiddingRequest input,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey, CancellationToken cancellationToken)
    {
        if (Request.Headers["Idempotency-Key"].Count != 1 ||
            !Guid.TryParseExact(idempotencyKey, "D", out var key) || key == Guid.Empty)
            return Task.FromResult<ActionResult<BiddingRequestResponse>>(Problem(statusCode: 400, title: "Supply one non-empty UUID as Idempotency-Key."));
        return Change(id, input.RowVersion, buyerId => requests.CancelAsync(buyerId, id, input.RowVersion!, input.Reason, cancellationToken, key), cancellationToken);
    }

    [HttpPost("{id:long}/extend")]
    [ProducesResponseType<BiddingRequestExtensionResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public Task<ActionResult<BiddingRequestExtensionResponse>> Extend(
        long id, [FromBody] ExtendBiddingRequest input,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey, CancellationToken cancellationToken)
    {
        if (Request.Headers["Idempotency-Key"].Count != 1 ||
            !Guid.TryParseExact(idempotencyKey, "D", out var key) || key == Guid.Empty)
            return Task.FromResult<ActionResult<BiddingRequestExtensionResponse>>(Problem(statusCode: 400, title: "Supply one non-empty UUID as Idempotency-Key."));
        return ExtendCore(id, input, key, cancellationToken);
    }

    private Task<ActionResult<BiddingRequestExtensionResponse>> ExtendCore(long id, ExtendBiddingRequest input,
        Guid idempotencyKey, CancellationToken cancellationToken) =>
        WithBuyer<BiddingRequestExtensionResponse>(async buyerId =>
        {
            if (id <= 0)
                return Invalid(nameof(id), "The request ID must be positive.");
            var result = await requests.ExtendAsync(buyerId, id, input, cancellationToken, idempotencyKey);
            return result.Outcome switch
            {
                BiddingRequestExtensionOutcome.Success => Ok(result.Extension),
                BiddingRequestExtensionOutcome.Missing => NotFound(),
                BiddingRequestExtensionOutcome.Invalid => Invalid("extension", result.Error ?? "The extension is invalid."),
                BiddingRequestExtensionOutcome.Conflict => Problem(
                    statusCode: StatusCodes.Status409Conflict, title: result.Error),
                _ => Problem(statusCode: StatusCodes.Status500InternalServerError)
            };
        }, cancellationToken);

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
