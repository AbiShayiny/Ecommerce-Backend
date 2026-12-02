using System.Globalization;
using Ecommerce_Backend.Application.DTOs.Notification;
using Ecommerce_Backend.Application.Services.Implementations.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Notification;
using Ecommerce_Backend.Domain.Constants;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Ecommerce_Backend.Controllers.Notification;

[ApiController]
[Authorize(Roles = UserRoles.Buyer + "," + UserRoles.Supplier + "," + UserRoles.Admin)]
[Route("api/notifications")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class NotificationsController(
    INotificationQueryService notifications,
    INotificationWriteService notificationWrites,
    ILogger<NotificationsController> logger) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<NotificationListResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status500InternalServerError)]
    public async Task<ActionResult<NotificationListResponse>> List(
        [FromQuery] NotificationListQuery query, CancellationToken cancellationToken)
    {
        var account = HttpContext.Features.Get<AuthenticatedJwtAccount>();
        if (account is null || account.UserId == Guid.Empty)
        {
            return Challenge();
        }

        try
        {
            var result = await notifications.ListAsync(account.UserId, query, cancellationToken);
            if (result is null)
            {
                ModelState.AddModelError("cursor", "The continuation cursor is invalid.");
                return ValidationProblem(ModelState);
            }

            return Ok(result);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested && IsUnavailable(exception))
        {
            logger.LogWarning(exception, "The Notifications inbox is temporarily unavailable.");
            return Problem(statusCode: 503, title: "Notifications are temporarily unavailable.");
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "The Notifications inbox query failed.");
            return Problem(statusCode: 500, title: "Notifications could not be retrieved.");
        }
    }

    [HttpPut("{notificationId}/read")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> MarkAsRead([FromRoute] string notificationId, CancellationToken cancellationToken)
    {
        var account = HttpContext.Features.Get<AuthenticatedJwtAccount>();
        if (account is null || account.UserId == Guid.Empty)
        {
            return Challenge();
        }

        if (!long.TryParse(notificationId, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ||
            id <= 0 || notificationId.Any(character => !char.IsAsciiDigit(character)))
        {
            ModelState.AddModelError(nameof(notificationId), "The notification ID must be a positive 64-bit integer.");
            return ValidationProblem(ModelState);
        }

        try
        {
            return await notificationWrites.MarkAsReadAsync(account.UserId, id, cancellationToken)
                ? NoContent()
                : NotFound();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested && IsUnavailable(exception))
        {
            logger.LogWarning(exception, "The Notifications inbox is temporarily unavailable during a read-state update.");
            return Problem(statusCode: 503, title: "Notifications are temporarily unavailable.");
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "The Notification read-state update failed.");
            return Problem(statusCode: 500, title: "The notification could not be marked as read.");
        }
    }

    private static bool IsUnavailable(Exception exception) =>
        SqlServerAvailability.IsUnavailable(exception) ||
        exception is InvalidOperationException { InnerException: { } cause } && SqlServerAvailability.IsUnavailable(cause);
}
