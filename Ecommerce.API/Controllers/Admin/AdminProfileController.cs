using Ecommerce_Backend.Application.DTOs.Admin;
using Ecommerce_Backend.Application.Services.Implementations.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Admin;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Application.Validators.Admin;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Infrastructure.ExternalServices.Authentication;
using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Ecommerce_Backend.Controllers.Admin;

[ApiController]
[Authorize(Roles = UserRoles.Admin)]
[Route("api/admin/profile")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
[ProducesResponseType(StatusCodes.Status403Forbidden)]
public sealed class AdminProfileController(
    IAdminProfileService profileService,
    IValidator<UpdateAdminProfileRequest> validator,
    ILogger<AdminProfileController> logger) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<AdminProfileResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status500InternalServerError)]
    public async Task<ActionResult<AdminProfileResponse>> Get(CancellationToken cancellationToken)
    {
        var account = HttpContext.Features.Get<AuthenticatedJwtAccount>();
        if (account is null || account.UserId == Guid.Empty)
        {
            return Challenge();
        }

        try
        {
            var result = await profileService.GetOwnProfileAsync(account, cancellationToken);
            return MapResult(result);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested &&
            SqlServerAvailability.IsUnavailable(exception))
        {
            logger.LogWarning(exception, "The database is unavailable during an Admin profile lookup.");
            return Problem(statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "Admin profile lookup is temporarily unavailable.");
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Admin profile lookup failed. Request ID {RequestId}.",
                HttpContext.TraceIdentifier);
            return Problem(statusCode: StatusCodes.Status500InternalServerError,
                title: "Unable to retrieve the Admin profile.");
        }
    }

    [HttpPut]
    [Consumes("application/json")]
    [ProducesResponseType<AdminProfileResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status415UnsupportedMediaType)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status500InternalServerError)]
    public async Task<ActionResult<AdminProfileResponse>> Put(
        [FromBody] UpdateAdminProfileRequest request, CancellationToken cancellationToken)
    {
        var account = HttpContext.Features.Get<AuthenticatedJwtAccount>();
        if (account is null || account.UserId == Guid.Empty)
        {
            return Challenge();
        }

        var validation = await validator.ValidateAsync(request, cancellationToken);
        if (!validation.IsValid)
        {
            foreach (var error in validation.Errors)
            {
                ModelState.AddModelError(error.PropertyName, error.ErrorMessage);
            }

            return ValidationProblem(ModelState);
        }

        try
        {
            var result = await profileService.UpdateOwnProfileAsync(account, request, cancellationToken);
            return MapResult(result);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested &&
            SqlServerAvailability.IsUnavailable(
                exception is DbUpdateException { InnerException: not null } updateException
                    ? updateException.InnerException!
                    : exception))
        {
            logger.LogWarning(exception, "The database is unavailable during an Admin profile update.");
            return Problem(statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "Admin profile update is temporarily unavailable.");
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Admin profile update failed. Request ID {RequestId}.",
                HttpContext.TraceIdentifier);
            return Problem(statusCode: StatusCodes.Status500InternalServerError,
                title: "Unable to update the Admin profile.");
        }
    }

    private ActionResult<AdminProfileResponse> MapResult(AdminProfileOperationResult result) =>
        result.Outcome switch
        {
            AdminProfileOperationOutcome.Succeeded when result.Profile is not null => Ok(result.Profile),
            AdminProfileOperationOutcome.Unauthenticated => Challenge(),
            AdminProfileOperationOutcome.AccessDenied => Forbid(),
            AdminProfileOperationOutcome.NotFound => Problem(
                title: "Admin profile not found.", statusCode: StatusCodes.Status404NotFound),
            AdminProfileOperationOutcome.Conflict => Problem(
                title: "The Admin profile changed during the request.",
                statusCode: StatusCodes.Status409Conflict),
            AdminProfileOperationOutcome.DatabaseUnavailable => Problem(
                title: "Admin profile operation is temporarily unavailable.",
                statusCode: StatusCodes.Status503ServiceUnavailable),
            _ => throw new InvalidOperationException("Unsupported Admin profile operation result.")
        };
}
