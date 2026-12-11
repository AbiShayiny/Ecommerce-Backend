using Ecommerce_Backend.Application.DTOs.Order;
using Ecommerce_Backend.Application.Repositories.Interfaces.Order;
using Ecommerce_Backend.Application.Services.Implementations.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Configuration;
using Ecommerce_Backend.Domain.Constants;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.EntityFrameworkCore;

namespace Ecommerce_Backend.Controllers.Supplier;

[ApiController]
[Authorize(Roles = UserRoles.Supplier)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class SupplierOrderProgressController(
    IOrderProgressRepository orders, ILogger<SupplierOrderProgressController> logger) : ControllerBase
{
    [HttpPut("/api/supplier/orders/{orderId:guid}/progress")]
    [ProducesResponseType<OrderProgressResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status500InternalServerError)]
    public async Task<ActionResult<OrderProgressResponse>> StartPreparing(
        Guid orderId, [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] OrderProgressRequest? request,
        CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "private, no-store";
        var account = HttpContext.Features.Get<AuthenticatedJwtAccount>();
        if (account is null || !Guid.TryParse(User.FindFirst(JwtOptions.SessionClaimType)?.Value, out var sessionId))
        {
            return Unauthorized();
        }

        if (orderId == Guid.Empty)
        {
            ModelState.AddModelError(nameof(orderId), "Order ID must be non-empty.");
            return ValidationProblem(ModelState);
        }

        if (request is null)
        {
            ModelState.AddModelError("body", "A preparation request is required.");
            return ValidationProblem(ModelState);
        }

        try
        {
            var result = await orders.StartPreparingAsync(orderId, account, sessionId, cancellationToken);
            return result.Outcome switch
            {
                OrderProgressOutcome.Success => Ok(result.Details),
                OrderProgressOutcome.Ineligible => Unauthorized(),
                OrderProgressOutcome.NotFound => NotFound(),
                OrderProgressOutcome.PickupHistoryUnknown => ProgressConflict(result.Outcome, "Pickup history is unknown."),
                OrderProgressOutcome.PaymentRecordInconsistent => ProgressConflict(result.Outcome, "The order payment record is inconsistent."),
                OrderProgressOutcome.InvalidFulfillmentTransition => ProgressConflict(result.Outcome, "The order has already reached pickup readiness or collection."),
                _ => throw new InvalidOperationException("Unexpected preparation result.")
            };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception) when (SqlServerAvailability.IsUnavailable(
            exception is (DbUpdateException or InvalidOperationException) && exception.InnerException is { } cause
                ? cause : exception))
        {
            logger.LogWarning("Order preparation is temporarily unavailable.");
            return Problem(statusCode: 503, title: "Order preparation is temporarily unavailable.");
        }
        catch (Exception)
        {
            logger.LogError("Order preparation failed. Request ID {RequestId}.", HttpContext.TraceIdentifier);
            return Problem(statusCode: 500, title: "Unable to start order preparation.");
        }
    }

    private ObjectResult ProgressConflict(OrderProgressOutcome outcome, string title) =>
        Problem(statusCode: 409, title: title,
            extensions: new Dictionary<string, object?> { ["code"] = outcome.ToString() });
}
