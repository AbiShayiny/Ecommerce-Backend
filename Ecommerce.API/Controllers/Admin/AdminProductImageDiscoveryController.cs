using Ecommerce_Backend.Application.DTOs.Admin;
using Ecommerce_Backend.Application.Services.Implementations.Admin;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Domain.Constants;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Ecommerce_Backend.Controllers.Admin;

[ApiController]
[Authorize(Roles = UserRoles.Admin)]
[Route("api/admin/products/images/moderation")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class AdminProductImageDiscoveryController(AdminProductImageDiscoveryService discovery) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<AdminPendingProductImagesResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<AdminPendingProductImagesResponse>> List([FromQuery] AdminProductImageDiscoveryQuery query,
        CancellationToken cancellationToken)
    {
        var admin = HttpContext.Features.Get<AuthenticatedJwtAccount>();
        if (admin is null || admin.UserId == Guid.Empty) return Challenge();
        var page = await discovery.ListAsync(admin, query, cancellationToken);
        return page is null ? Forbid() : Ok(page);
    }
}
