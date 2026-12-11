using Ecommerce_Backend.Application.DTOs.Order;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Application.Services.Implementations;
using Ecommerce_Backend.Application.Services.Implementations.Auth;
using Ecommerce_Backend.Domain.Constants;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Ecommerce_Backend.Controllers.Order;

[ApiController]
[Authorize(Roles = UserRoles.Buyer)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class OrdersController(OrderReadService orderReadService, ILogger<OrdersController> logger) : ControllerBase
{
    [HttpGet("/api/orders")]
    [ProducesResponseType<BuyerOrderHistoryResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status500InternalServerError)]
    public async Task<ActionResult<BuyerOrderHistoryResponse>> ListHistory(
        [FromQuery] BuyerOrderHistoryQuery query, CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "private, no-store";
        var account = HttpContext.Features.Get<AuthenticatedJwtAccount>();
        if (account is null)
        {
            return Unauthorized();
        }

        foreach (var field in new[] { "page", "pageSize", "orderId", "orderPaymentState", "paymentMethod", "paymentStatus" })
        {
            if (Request.Query.TryGetValue(field, out var values) &&
                (values.Count != 1 || string.IsNullOrWhiteSpace(values[0]) || values[0]!.Contains(',')))
            {
                ModelState.AddModelError(field, "Supply one non-empty value.");
            }
        }

        if (!ModelState.IsValid)
        {
            return ValidationProblem(ModelState);
        }

        try
        {
            return Ok(await orderReadService.ListOwnedAsync(account.UserId, query, cancellationToken));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception) when (SqlServerAvailability.IsUnavailable(exception) ||
            exception is InvalidOperationException { InnerException: { } cause } && SqlServerAvailability.IsUnavailable(cause))
        {
            logger.LogWarning(exception, "Temporary persistence failure while reading Buyer order history.");
            return Problem(statusCode: 503, title: "Order history is temporarily unavailable.");
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Failed to read Buyer order history.");
            return Problem(statusCode: 500, title: "Order history could not be retrieved.");
        }
    }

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
