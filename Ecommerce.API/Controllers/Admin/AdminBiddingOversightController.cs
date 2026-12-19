using Ecommerce_Backend.Application.DTOs.Bidding;
using Ecommerce_Backend.Application.Services.Implementations.Bidding;
using Ecommerce_Backend.Domain.Constants;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Ecommerce_Backend.Controllers.Admin;

/// <summary>Read-only Admin oversight of all reverse-bidding requests.</summary>
[ApiController]
[Authorize(Roles = UserRoles.Admin)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class AdminBiddingOversightController(BiddingInsightsService insights) : ControllerBase
{
    [HttpGet("/api/admin/bidding/dashboard")]
    public async Task<ActionResult<AdminBiddingDashboardResponse>> Dashboard(CancellationToken ct) =>
        Ok(await insights.AdminDashboardAsync(ct));

    [HttpGet("/api/admin/bidding/v2/requests")]
    public async Task<ActionResult<AdminBiddingRequestPage>> Requests(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 25, [FromQuery] string? search = null,
        [FromQuery] string? status = null, CancellationToken ct = default)
    {
        if (search is { Length: > 200 }) return ValidationProblem(detail: "Search must be at most 200 characters.");
        return Ok(await insights.AdminListAsync(page, pageSize, search, status, ct));
    }

    [HttpGet("/api/admin/bidding/v2/requests/{id:long}")]
    public async Task<ActionResult<AdminBiddingDetailsResponse>> Details(long id, CancellationToken ct) =>
        await insights.AdminDetailsAsync(id, ct) is { } details ? Ok(details) : NotFound();

    [HttpGet("/api/admin/bidding/v2/requests/{id:long}/audit-history")]
    public async Task<ActionResult<BiddingTimelineResponse>> AuditHistory(
        long id, [FromQuery] int page = 1, [FromQuery] int pageSize = 25, CancellationToken ct = default) =>
        await insights.AdminTimelineAsync(id, page, pageSize, ct) is { } timeline ? Ok(timeline) : NotFound();
}
