using Ecommerce_Backend.Application.DTOs.Buyer;
using Ecommerce_Backend.Application.Services.Implementations.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Buyer;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Configuration;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Net.Http.Headers;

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
            if (profile is null) return NotFound();
            SetETag(profile);
            return Ok(profile);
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
    [ProducesResponseType(StatusCodes.Status412PreconditionFailed)]
    [ProducesResponseType(StatusCodes.Status428PreconditionRequired)]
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

        if (!Guid.TryParseExact(User.FindFirst(JwtOptions.SessionClaimType)?.Value, "D", out var sessionId) || sessionId == Guid.Empty)
            return Unauthorized();
        if (!Request.Headers.TryGetValue(HeaderNames.IfMatch, out var values) || values.Count == 0)
            return Problem(statusCode: StatusCodes.Status428PreconditionRequired, title: "The If-Match header is required.");
        if (!TryParseVersion(values, out var expectedVersion))
        {
            ModelState.AddModelError(HeaderNames.IfMatch, "Provide exactly one strong Buyer profile ETag.");
            return ValidationProblem(ModelState);
        }

        try
        {
            var result = await profiles.ReplaceOwnedAsync(account, sessionId, request, expectedVersion, cancellationToken);
            if (result.IsUnauthorized) return Unauthorized();
            if (result.IsIneligible)
            {
                return Forbid();
            }

            if (result.IsStale)
                return Problem(statusCode: StatusCodes.Status412PreconditionFailed, title: "The Buyer profile changed. Reload before saving.");
            if (result.Profile is not { } profile) return NotFound();
            SetETag(profile);
            return Ok(profile);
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

    private void SetETag(BuyerProfileResponse profile) =>
        Response.Headers[HeaderNames.ETag] = $"\"{Convert.ToBase64String(BuyerProfileVersion.Calculate(profile))}\"";

    private static bool TryParseVersion(Microsoft.Extensions.Primitives.StringValues values, out byte[] version)
    {
        version = [];
        if (values.Count != 1 || !EntityTagHeaderValue.TryParse(values[0], out var tag) || tag.IsWeak)
            return false;
        var raw = tag.Tag.ToString();
        if (raw.Length < 2 || raw[0] != '"' || raw[^1] != '"') return false;
        try
        {
            var bytes = Convert.FromBase64String(raw[1..^1]);
            if (bytes.Length != 32 || raw != $"\"{Convert.ToBase64String(bytes)}\"") return false;
            version = bytes;
            return true;
        }
        catch (FormatException) { return false; }
    }
}
