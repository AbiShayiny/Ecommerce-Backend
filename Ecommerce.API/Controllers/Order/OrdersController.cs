using Ecommerce_Backend.Application.DTOs.Order;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Application.Services.Implementations;
using Ecommerce_Backend.Domain.Constants;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Ecommerce_Backend.Controllers.Order;

[ApiController]
[Authorize(Roles = UserRoles.Buyer)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class OrdersController(OrderReadService orderReadService) : ControllerBase
{
    [HttpGet("/api/orders/{orderId:guid}")]
    [ProducesResponseType<OrderDetailsResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<OrderDetailsResponse>> GetDetails(
        Guid orderId, CancellationToken cancellationToken)
    {
        var account = HttpContext.Features.Get<AuthenticatedJwtAccount>();
        if (account is null)
        {
            return Unauthorized();
        }

        var order = await orderReadService.FindOwnedAsync(orderId, account.UserId, cancellationToken);
        if (order is null)
        {
            return NotFound();
        }

        if (order.Payment is null)
        {
            return Problem(statusCode: StatusCodes.Status409Conflict, title: "The order payment record is unavailable.");
        }

        return Ok(order);
    }
}
