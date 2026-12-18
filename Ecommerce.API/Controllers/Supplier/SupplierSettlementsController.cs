using Ecommerce_Backend.Application.DTOs.Settlement;
using Ecommerce_Backend.Application.Services.Implementations.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Settlement;
using Ecommerce_Backend.Domain.Constants;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Ecommerce_Backend.Controllers.Supplier;

[ApiController]
[Authorize(Roles = UserRoles.Supplier)]
[Route("api/supplier/settlements")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class SupplierSettlementsController(ISettlementService settlements) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<SettlementPageResponse>> List(
        [FromQuery] SettlementListQuery query, CancellationToken cancellationToken)
    {
        var account = HttpContext.Features.Get<AuthenticatedJwtAccount>();
        if (account is null || account.UserId == Guid.Empty) return Challenge();
        var result = await settlements.ListSupplierAsync(account, query, cancellationToken);
        return result is null ? Forbid() : Ok(result);
    }

    [HttpGet("{settlementId:guid}")]
    public async Task<ActionResult<SettlementDetailsResponse>> Get(
        Guid settlementId, CancellationToken cancellationToken)
    {
        if (settlementId == Guid.Empty) return NotFound();
        var account = HttpContext.Features.Get<AuthenticatedJwtAccount>();
        if (account is null || account.UserId == Guid.Empty) return Challenge();
        var result = await settlements.GetSupplierAsync(account, settlementId, cancellationToken);
        return result is null ? NotFound() : Ok(result);
    }
}
