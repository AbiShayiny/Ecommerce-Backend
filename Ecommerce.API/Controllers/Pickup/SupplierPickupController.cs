using Ecommerce_Backend.Application.DTOs.Pickup;
using Ecommerce_Backend.Application.Services.Implementations.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Pickup;
using Ecommerce_Backend.Domain.Constants;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Ecommerce_Backend.Controllers.Pickup;

[ApiController]
[Authorize(Roles = UserRoles.Supplier)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[ProducesResponseType<PickupTransitionResponse>(StatusCodes.Status200OK)]
[ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
[ProducesResponseType(StatusCodes.Status403Forbidden)]
[ProducesResponseType(StatusCodes.Status404NotFound)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status500InternalServerError)]
public sealed class SupplierPickupController(
    IPickupWriteService pickup, ILogger<SupplierPickupController> logger) : ControllerBase
{
    [HttpPut("/api/supplier/orders/{orderId:guid}/pickup/ready")]
    public Task<ActionResult<PickupTransitionResponse>> MarkReady(Guid orderId, CancellationToken cancellationToken) =>
        Execute(orderId, confirming: false, cancellationToken);

    [HttpPut("/api/supplier/orders/{orderId:guid}/pickup/confirm")]
    public Task<ActionResult<PickupTransitionResponse>> ConfirmCollection(Guid orderId, CancellationToken cancellationToken) =>
        Execute(orderId, confirming: true, cancellationToken);

    private async Task<ActionResult<PickupTransitionResponse>> Execute(
        Guid orderId, bool confirming, CancellationToken cancellationToken)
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

        if (Request.ContentLength > 0 ||
            (Request.ContentLength is null &&
             HttpContext.Features.Get<IHttpRequestBodyDetectionFeature>()?.CanHaveBody == true &&
             await Request.Body.ReadAsync(new byte[1], cancellationToken) != 0))
        {
            ModelState.AddModelError("body", "This operation requires an empty request body.");
            return ValidationProblem(ModelState);
        }

        try
        {
            var result = confirming
                ? await pickup.ConfirmCollectionAsync(orderId, account, cancellationToken)
                : await pickup.MarkReadyAsync(orderId, account, cancellationToken);
            return result.Outcome switch
            {
                PickupWriteOutcome.Applied or PickupWriteOutcome.AlreadyApplied => Ok(result.Details),
                PickupWriteOutcome.Forbidden => Forbid(),
                PickupWriteOutcome.NotFound => NotFound(),
                PickupWriteOutcome.PickupHistoryUnknown => PickupConflict(result.Outcome, "Pickup history is unknown."),
                PickupWriteOutcome.PaymentRecordInconsistent => PickupConflict(result.Outcome, "The order payment record is inconsistent."),
                PickupWriteOutcome.LocationUnavailable => PickupConflict(result.Outcome, "The order collection location is unavailable."),
                PickupWriteOutcome.NotReady => PickupConflict(result.Outcome, "The order is not ready for pickup."),
                PickupWriteOutcome.PaymentRequired => PickupConflict(result.Outcome, confirming
                    ? "Payment must be verified before confirming collection."
                    : "Online payment must be verified before marking the order ready."),
                _ => throw new InvalidOperationException("Unexpected Pickup transition outcome.")
            };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested &&
            SqlServerAvailability.IsUnavailable(
                exception is (DbUpdateException or InvalidOperationException) && exception.InnerException is { } cause
                    ? cause
                    : exception))
        {
            logger.LogWarning("Order pickup update is temporarily unavailable.");
            return Problem(statusCode: StatusCodes.Status503ServiceUnavailable,
                title: confirming ? "Order collection is temporarily unavailable." : "Order pickup readiness is temporarily unavailable.");
        }
        catch (Exception)
        {
            logger.LogError("Order pickup update failed. Request ID {RequestId}.", HttpContext.TraceIdentifier);
            return Problem(statusCode: StatusCodes.Status500InternalServerError,
                title: confirming ? "Unable to confirm order collection." : "Unable to mark the order ready for pickup.");
        }
    }

    private ObjectResult PickupConflict(PickupWriteOutcome outcome, string title) =>
        Problem(statusCode: StatusCodes.Status409Conflict, title: title,
            extensions: new Dictionary<string, object?> { ["code"] = outcome.ToString() });
}
