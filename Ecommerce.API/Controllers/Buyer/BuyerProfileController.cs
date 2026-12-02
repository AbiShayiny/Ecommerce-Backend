using Ecommerce_Backend.Application.DTOs.Buyer;
using Ecommerce_Backend.Application.Services.Implementations.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Buyer;
using Ecommerce_Backend.Domain.Constants;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Ecommerce_Backend.Controllers.Buyer;

[ApiController]
[Authorize(Roles = UserRoles.Buyer)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class BuyerProfileController(IBuyerProfileService profiles, ILogger<BuyerProfileController> logger) : ControllerBase
{
    [HttpGet("/api/buyer/profile")]
    [ProducesResponseType<BuyerProfileResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status500InternalServerError)]
    public async Task<ActionResult<BuyerProfileResponse>> Get(CancellationToken cancellationToken)
    {
        var account = HttpContext.Features.Get<AuthenticatedJwtAccount>();
        if (account is null || account.UserId == Guid.Empty)
        {
            return Challenge();
        }

        try
        {
            var profile = await profiles.FindOwnedAsync(account.UserId, cancellationToken);
            return profile is null ? NotFound() : Ok(profile);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested &&
            (SqlServerAvailability.IsUnavailable(exception) ||
             exception is InvalidOperationException { InnerException: { } cause } && SqlServerAvailability.IsUnavailable(cause)))
        {
            logger.LogWarning("Buyer profile lookup is temporarily unavailable.");
            return Problem(statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "Buyer profile lookup is temporarily unavailable.");
        }
        catch (Exception)
        {
            logger.LogError("Buyer profile lookup failed. Request ID {RequestId}.", HttpContext.TraceIdentifier);
            return Problem(statusCode: StatusCodes.Status500InternalServerError,
                title: "Unable to retrieve the Buyer profile.");
        }
    }

    [HttpPut("/api/buyer/profile")]
    [Consumes("application/json")]
    [ProducesResponseType<BuyerProfileResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status415UnsupportedMediaType)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status500InternalServerError)]
    public async Task<ActionResult<BuyerProfileResponse>> Replace(
        [FromBody] UpdateBuyerProfileRequest request, CancellationToken cancellationToken)
    {
        var account = HttpContext.Features.Get<AuthenticatedJwtAccount>();
        if (account is null || account.UserId == Guid.Empty)
        {
            return Challenge();
        }

        try
        {
            var result = await profiles.ReplaceOwnedAsync(account, request, cancellationToken);
            if (result.IsIneligible)
            {
                return Forbid();
            }

            return result.Profile is { } profile ? Ok(profile) : NotFound();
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
            logger.LogWarning("Buyer profile update is temporarily unavailable.");
            return Problem(statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "Buyer profile update is temporarily unavailable.");
        }
        catch (Exception)
        {
            logger.LogError("Buyer profile update failed. Request ID {RequestId}.", HttpContext.TraceIdentifier);
            return Problem(statusCode: StatusCodes.Status500InternalServerError,
                title: "Unable to update the Buyer profile.");
        }
    }
}
