using Ecommerce_Backend.Application.DTOs.Pickup;
using Ecommerce_Backend.Application.Services.Implementations.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Pickup;
using Ecommerce_Backend.Domain.Constants;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Ecommerce_Backend.Controllers.Pickup;

[ApiController]
[Authorize(Roles = UserRoles.Buyer)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class PickupController(IPickupReadService pickup, ILogger<PickupController> logger) : ControllerBase
{
    [HttpGet("/api/orders/{orderId:guid}/pickup")]
    [ProducesResponseType<PickupDetailsResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status500InternalServerError)]
    public async Task<ActionResult<PickupDetailsResponse>> Get(Guid orderId, CancellationToken cancellationToken)
    {
        var account = HttpContext.Features.Get<AuthenticatedJwtAccount>();
        if (account is null || account.UserId == Guid.Empty)
        {
            return Challenge();
        }

        if (orderId == Guid.Empty)
        {
            ModelState.AddModelError(nameof(orderId), "Order ID must be non-empty.");
            return ValidationProblem(ModelState);
        }

        try
        {
            var result = await pickup.FindOwnedAsync(orderId, account.UserId, cancellationToken);
            if (result.PaymentRecordInconsistent)
            {
                return Problem(statusCode: StatusCodes.Status409Conflict,
                    title: "The order payment record is inconsistent.",
                    extensions: new Dictionary<string, object?> { ["code"] = "PaymentRecordInconsistent" });
            }

            return result.Details is { } details ? Ok(details) : NotFound();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested &&
            SqlServerAvailability.IsUnavailable(exception is InvalidOperationException { InnerException: { } cause }
                ? cause
                : exception))
        {
            logger.LogWarning("Order pickup details are temporarily unavailable.");
            return Problem(statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "Order pickup details are temporarily unavailable.");
        }
        catch (Exception)
        {
            logger.LogError("Order pickup details could not be retrieved. Request ID {RequestId}.",
                HttpContext.TraceIdentifier);
            return Problem(statusCode: StatusCodes.Status500InternalServerError,
                title: "Order pickup details could not be retrieved.");
        }
    }
}
