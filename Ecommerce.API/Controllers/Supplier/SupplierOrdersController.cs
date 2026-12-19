using Ecommerce_Backend.Application.DTOs.Order;
using Ecommerce_Backend.Application.Services.Implementations;
using Ecommerce_Backend.Application.Services.Implementations.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Domain.Constants;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Ecommerce_Backend.Controllers.Supplier;

[ApiController]
[Authorize(Roles = UserRoles.Supplier)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class SupplierOrdersController(OrderReadService orders, ILogger<SupplierOrdersController> logger) : ControllerBase
{
    [HttpGet("/api/supplier/orders/{orderId:guid}")]
    [ProducesResponseType<OrderDetailsResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<OrderDetailsResponse>> Get(Guid orderId, CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "private, no-store";
        var account = HttpContext.Features.Get<AuthenticatedJwtAccount>();
        if (account is null)
        {
            return Unauthorized();
        }

        try
        {
            var (eligible, order) = await orders.FindSupplierOwnedAsync(account, orderId, cancellationToken);
            if (!eligible) return Unauthorized();
            return order is null ? NotFound() : Ok(order);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception) when (SqlServerAvailability.IsUnavailable(exception) ||
            exception is InvalidOperationException { InnerException: { } cause } && SqlServerAvailability.IsUnavailable(cause))
        {
            logger.LogWarning(exception, "Temporary persistence failure while reading a Supplier order.");
            return Problem(statusCode: 503, title: "Supplier order is temporarily unavailable.");
        }
    }

    [HttpGet("/api/supplier/orders")]
    [ProducesResponseType<SupplierOrderListResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status500InternalServerError)]
    public async Task<ActionResult<SupplierOrderListResponse>> List(
        [FromQuery, Bind(Prefix = "")] BuyerOrderHistoryQuery query, CancellationToken cancellationToken)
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
            var page = await orders.ListSupplierOwnedAsync(account, query, cancellationToken);
            return page is null ? Unauthorized() : Ok(page);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception) when (SqlServerAvailability.IsUnavailable(exception) ||
            exception is InvalidOperationException { InnerException: { } cause } && SqlServerAvailability.IsUnavailable(cause))
        {
            logger.LogWarning(exception, "Temporary persistence failure while reading Supplier orders.");
            return Problem(statusCode: 503, title: "Supplier orders are temporarily unavailable.");
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Failed to read Supplier orders.");
            return Problem(statusCode: 500, title: "Supplier orders could not be retrieved.");
        }
    }
}
