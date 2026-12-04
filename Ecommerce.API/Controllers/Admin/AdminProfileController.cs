using System.Security.Claims;
using Ecommerce_Backend.Application.DTOs.Admin;
using Ecommerce_Backend.Application.Services.Implementations.Auth;
using Ecommerce_Backend.Application.Services.Implementations.Admin;
using Ecommerce_Backend.Application.Services.Interfaces.Admin;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Application.Validators.Admin;
using Ecommerce_Backend.Configuration;
using Ecommerce_Backend.Domain.Constants;
using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Ecommerce_Backend.Controllers.Admin;

[ApiController]
[Authorize(Roles = UserRoles.Admin)]
[Route("api/admin/profile")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
[ProducesResponseType(StatusCodes.Status403Forbidden)]
public sealed class AdminProfileController(
    IAdminProfileReadService profileService,
    IAdminProfileUpdateService profileUpdateService,
    IValidator<UpdateAdminProfileRequest> updateValidator,
    ILogger<AdminProfileController> logger) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<AdminProfileResponse>(StatusCodes.Status200OK)]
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
            return result.Outcome switch
            {
                AdminProfileReadOutcome.Succeeded when result.Profile is not null => Ok(result.Profile),
                AdminProfileReadOutcome.Unauthenticated => Challenge(),
                AdminProfileReadOutcome.AccessDenied => Forbid(),
                _ => throw new InvalidOperationException("Unsupported Admin profile read result.")
            };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested &&
            (SqlServerAvailability.IsUnavailable(exception) ||
             exception is InvalidOperationException { InnerException: { } cause } &&
             SqlServerAvailability.IsUnavailable(cause)))
        {
            logger.LogWarning("Admin profile lookup is temporarily unavailable.");
            return Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "Admin profile lookup is temporarily unavailable.");
        }
        catch (Exception)
        {
            logger.LogError("Admin profile lookup failed. Request ID {RequestId}.", HttpContext.TraceIdentifier);
            return Problem(
                statusCode: StatusCodes.Status500InternalServerError,
                title: "Unable to retrieve the Admin profile.");
        }
    }

    [HttpPut]
    [Consumes("application/json")]
    [ProducesResponseType<AdminProfileResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status415UnsupportedMediaType)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status500InternalServerError)]
    public async Task<ActionResult<AdminProfileResponse>> Put(
        [FromBody] UpdateAdminProfileRequest request,
        CancellationToken cancellationToken)
    {
        var account = HttpContext.Features.Get<AuthenticatedJwtAccount>();
        if (account is null || account.UserId == Guid.Empty ||
            !TryReadSessionId(User, out var sessionId))
        {
            return Challenge();
        }

        var validation = await updateValidator.ValidateAsync(request, cancellationToken);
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
            var result = await profileUpdateService.UpdateOwnProfileAsync(
                account, sessionId, request, cancellationToken);

            return result.Outcome switch
            {
                AdminProfileUpdateOutcome.Succeeded when result.Profile is not null => Ok(result.Profile),
                AdminProfileUpdateOutcome.Unauthenticated => Challenge(),
                AdminProfileUpdateOutcome.Conflict => Problem(
                    title: "The Admin profile changed during the request. Refresh the profile and retry.",
                    statusCode: StatusCodes.Status409Conflict),
                AdminProfileUpdateOutcome.DatabaseUnavailable => Problem(
                    title: "Admin profile update is temporarily unavailable.",
                    statusCode: StatusCodes.Status503ServiceUnavailable),
                _ => throw new InvalidOperationException("Unsupported Admin profile update result.")
            };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested &&
            AdminProfileExceptionClassifier.IsDatabaseUnavailable(exception))
        {
            logger.LogWarning("Admin profile update is temporarily unavailable.");
            return Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "Admin profile update is temporarily unavailable.");
        }
        catch (Exception)
        {
            logger.LogError("Admin profile update failed. Request ID {RequestId}.", HttpContext.TraceIdentifier);
            return Problem(
                statusCode: StatusCodes.Status500InternalServerError,
                title: "Unable to update the Admin profile.");
        }
    }

    private static bool TryReadSessionId(ClaimsPrincipal principal, out Guid sessionId)
    {
        sessionId = Guid.Empty;
        var identities = principal.Identities.Where(identity => identity.IsAuthenticated).Take(2).ToArray();
        if (identities.Length != 1)
        {
            return false;
        }

        var claims = identities[0].FindAll(JwtOptions.SessionClaimType).Take(2).ToArray();
        return claims.Length == 1 && claims[0].Value.Length == 36 &&
            Guid.TryParseExact(claims[0].Value, "D", out sessionId) && sessionId != Guid.Empty;
    }
}
