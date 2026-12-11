using Ecommerce_Backend.Application.DTOs.Bidding;
using Ecommerce_Backend.Application.Services.Interfaces.Bidding;
using Ecommerce_Backend.Domain.Constants;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Ecommerce_Backend.Controllers.Buyer;

[ApiController]
[Authorize(Roles = UserRoles.Buyer)]
[Route("api/buyer/bidding/settings")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class BuyerBiddingSettingsController(IBiddingSettingsService service) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<BiddingSettingsResponse>> Get(CancellationToken cancellationToken) =>
        Ok(await service.GetBuyerSettingsAsync(cancellationToken));
}
