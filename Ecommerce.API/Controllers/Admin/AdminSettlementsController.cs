using Ecommerce_Backend.Application.DTOs.Settlement;
using Ecommerce_Backend.Application.Repositories.Interfaces.Settlement;
using Ecommerce_Backend.Application.Services.Implementations.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Settlement;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Domain.Enums.Settlement;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Ecommerce_Backend.Controllers.Admin;

[ApiController]
[Authorize(Roles = UserRoles.Admin)]
[Route("api/admin/settlements")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class AdminSettlementsController(ISettlementService settlements) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<SettlementPageResponse>> List(
        [FromQuery] AdminSettlementListQuery query, CancellationToken cancellationToken)
    {
        var account = HttpContext.Features.Get<AuthenticatedJwtAccount>();
        if (account is null || account.UserId == Guid.Empty) return Challenge();
        var result = await settlements.ListAdminAsync(account, query, cancellationToken);
        return result is null ? Forbid() : Ok(result);
    }

    [HttpGet("{settlementId:guid}")]
    public async Task<ActionResult<SettlementDetailsResponse>> Get(
        Guid settlementId, CancellationToken cancellationToken)
    {
        if (settlementId == Guid.Empty) return NotFound();
        var account = HttpContext.Features.Get<AuthenticatedJwtAccount>();
        if (account is null || account.UserId == Guid.Empty) return Challenge();
        var result = await settlements.GetAdminAsync(account, settlementId, cancellationToken);
        return result is null ? NotFound() : Ok(result);
    }

    [HttpPut("{settlementId:guid}/approve")]
    public Task<ActionResult<SettlementDetailsResponse>> Approve(Guid settlementId, CancellationToken cancellationToken) =>
        Transition(settlementId, SettlementStatus.Approved, cancellationToken);

    [HttpPut("{settlementId:guid}/reject")]
    public Task<ActionResult<SettlementDetailsResponse>> Reject(Guid settlementId, CancellationToken cancellationToken) =>
        Transition(settlementId, SettlementStatus.Rejected, cancellationToken);

    [HttpPut("{settlementId:guid}/mark-paid")]
    public Task<ActionResult<SettlementDetailsResponse>> MarkPaid(Guid settlementId, CancellationToken cancellationToken) =>
        Transition(settlementId, SettlementStatus.Paid, cancellationToken);

    private async Task<ActionResult<SettlementDetailsResponse>> Transition(
        Guid settlementId, SettlementStatus target, CancellationToken cancellationToken)
    {
        if (settlementId == Guid.Empty) return NotFound();
        var account = HttpContext.Features.Get<AuthenticatedJwtAccount>();
        if (account is null || account.UserId == Guid.Empty) return Challenge();
        var result = await settlements.TransitionAsync(account, settlementId, target, cancellationToken);
        return result.Status switch
        {
            SettlementMutationStatus.Updated or SettlementMutationStatus.AlreadyApplied
                when result.Settlement is not null => Ok(result.Settlement),
            SettlementMutationStatus.InvalidTransition or SettlementMutationStatus.Conflict =>
                Problem(statusCode: StatusCodes.Status409Conflict,
                    title: "The settlement is no longer eligible for this action."),
            _ => NotFound()
        };
    }
}
