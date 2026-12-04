using Ecommerce_Backend.Application.DTOs.Admin;
using Ecommerce_Backend.Application.Services.Implementations.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Admin;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Domain.Constants;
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
}
