using Ecommerce_Backend.Application.DTOs.Order;
using Ecommerce_Backend.Application.Services.Implementations;
using Ecommerce_Backend.Application.Services.Implementations.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Configuration;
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
    [ProducesResponseType<SupplierOrderDetailsResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status500InternalServerError)]
    public async Task<ActionResult<SupplierOrderDetailsResponse>> GetDetails(
        Guid orderId, CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "private, no-store";
        var account = HttpContext.Features.Get<AuthenticatedJwtAccount>();
        if (account is null || !Guid.TryParseExact(
            User.FindFirst(JwtOptions.SessionClaimType)?.Value, "D", out var sessionId) || sessionId == Guid.Empty)
        {
            return Unauthorized();
        }

        if (orderId == Guid.Empty)
        {
            ModelState.AddModelError(nameof(orderId), "Order ID must be non-empty.");
            return ValidationProblem(ModelState);
        }

        try
        {
            var details = await orders.FindSupplierOwnedAsync(account, orderId, cancellationToken);
            return details is null ? NotFound() : Ok(details);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception) when (SqlServerAvailability.IsUnavailable(exception) ||
            exception is InvalidOperationException { InnerException: { } cause } && SqlServerAvailability.IsUnavailable(cause))
        {
            logger.LogWarning(exception, "Temporary persistence failure while reading Supplier order details.");
            return Problem(statusCode: 503, title: "Supplier order details are temporarily unavailable.");
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Failed to read Supplier order details. Request ID {RequestId}.", HttpContext.TraceIdentifier);
            return Problem(statusCode: 500, title: "Supplier order details could not be retrieved.");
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
