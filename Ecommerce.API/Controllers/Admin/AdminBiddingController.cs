using Ecommerce_Backend.Application.DTOs.Bidding;
using Ecommerce_Backend.Application.Services.Implementations.Bidding;
using Ecommerce_Backend.Application.Services.Interfaces.Bidding;
using Ecommerce_Backend.Domain.Constants;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Ecommerce_Backend.Controllers.Admin;

[ApiController]
[Authorize(Roles = UserRoles.Admin)]
[Route("api/admin/bidding")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
[ProducesResponseType(StatusCodes.Status403Forbidden)]
public sealed class AdminBiddingController(AdminBiddingReadService reads, IBiddingRequestService requests) : ControllerBase
{
    [HttpGet("requests")]
    public async Task<ActionResult<AdminBiddingRequestPage>> List([FromQuery] AdminBiddingListQuery query, CancellationToken ct) =>
        Ok(await reads.ListAsync(query, ct));

    [HttpGet("v2/requests")]
    [ProducesResponseType<AdminBiddingRequestPageV2>(StatusCodes.Status200OK)]
    public async Task<ActionResult<AdminBiddingRequestPageV2>> ListV2([FromQuery] AdminBiddingListQuery query, CancellationToken ct) =>
        Ok(AdminBiddingRequestPageV2.From(await reads.ListAsync(query, ct)));

    [HttpGet("requests/{id}")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<AdminBiddingRequestDetails>> Details(long id, CancellationToken ct)
    {
        if (id <= 0)
            return InvalidId();
        var details = await reads.DetailsAsync(id, ct);
        return details is null ? NotFound() : Ok(details);
    }

    [HttpGet("v2/requests/{id:long}")]
    [ProducesResponseType<AdminBiddingRequestDetailsV2>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<AdminBiddingRequestDetailsV2>> DetailsV2(long id, CancellationToken ct)
    {
        if (id <= 0) return InvalidId();
        var details = await reads.DetailsAsync(id, ct);
        return details is null ? NotFound() : Ok(AdminBiddingRequestDetailsV2.From(details));
    }

    [HttpGet("dashboard")]
    public async Task<ActionResult<AdminBiddingDashboard>> Dashboard([FromQuery] AdminBiddingDateRange query, CancellationToken ct) =>
        Ok(await reads.DashboardAsync(query, ct));

    [HttpGet("requests/{id}/audit-history")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<BiddingTimelineResponse>> Audit(long id, [FromQuery] BiddingTimelineQuery query, CancellationToken ct)
    {
        if (id <= 0)
            return InvalidId();
        var timeline = await requests.GetTimelineAsync(null, id, query, ct);
        return timeline is null ? NotFound() : Ok(timeline);
    }

    [HttpGet("v2/requests/{id:long}/audit-history")]
    [ProducesResponseType<BiddingTimelineResponseV2>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<BiddingTimelineResponseV2>> AuditV2(long id, [FromQuery] BiddingTimelineQuery query, CancellationToken ct)
    {
        if (id <= 0) return InvalidId();
        var timeline = await requests.GetTimelineAsync(null, id, query, ct);
        return timeline is null ? NotFound() : Ok(BiddingTimelineResponseV2.From(timeline));
    }

    private ActionResult InvalidId()
    {
        ModelState.AddModelError("id", "The request ID must be positive.");
        return ValidationProblem(ModelState);
    }
}
