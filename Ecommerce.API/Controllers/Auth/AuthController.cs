using Ecommerce_Backend.Application.DTOs.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Ecommerce_Backend.Controllers.Auth;

[ApiController]
[Route("api/auth")]
public sealed class AuthController(
    IGoogleChallengeService googleChallengeService,
    IConfiguration configuration,
    ILogger<AuthController> logger) : ControllerBase
{
    internal const string GoogleChallengeRateLimitPolicy = "GoogleChallenge";
    internal const string PasswordLoginRateLimitPolicy = "PasswordLogin";
    internal const string GoogleChallengeCookieName = "__Host-google-challenge";
    private const string AllowedOriginKey = "GoogleAuth:AllowedOrigin";

    [AllowAnonymous]
    [HttpPost("login")]
    [EnableRateLimiting(PasswordLoginRateLimitPolicy)]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None, Order = -3000)]
    [ProducesResponseType<LoginResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status500InternalServerError)]
    public async Task<ActionResult<LoginResponse>> Login(
        [FromBody] LoginRequest request,
        [FromServices] IPasswordLoginService passwordLoginService,
        CancellationToken cancellationToken)
    {
        if (!Request.IsHttps)
        {
            return BadRequest();
        }

        LoginResponse? response;

        try
        {
            response = await passwordLoginService.LoginAsync(request, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception)
        {
            logger.LogError(
                "Password login failed unexpectedly. Request ID {RequestId}.",
                HttpContext.TraceIdentifier);

            return Problem(
                title: "Unable to complete sign-in.",
                statusCode: StatusCodes.Status500InternalServerError);
        }

        if (response is null)
        {
            return Problem(
                title: "Authentication failed.",
                statusCode: StatusCodes.Status401Unauthorized);
        }

        return Ok(response);
    }

    [AllowAnonymous]
    [HttpPost("google/challenge")]
    [EnableRateLimiting(GoogleChallengeRateLimitPolicy)]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    [ProducesResponseType<GoogleChallengeResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(StatusCodes.Status500InternalServerError)]
    public async Task<ActionResult<GoogleChallengeResponse>> CreateGoogleChallenge(
        CancellationToken cancellationToken)
    {
        if (!Request.IsHttps)
        {
            return BadRequest();
        }

        var allowedOrigin = configuration[AllowedOriginKey];
        var requestOrigin = Request.Headers.Origin;

        if (requestOrigin.Count != 1 ||
            !Uri.TryCreate(allowedOrigin, UriKind.Absolute, out var origin) ||
            origin.Scheme != Uri.UriSchemeHttps ||
            string.IsNullOrEmpty(origin.Host) ||
            !string.IsNullOrEmpty(origin.UserInfo) ||
            !string.Equals(allowedOrigin, origin.GetLeftPart(UriPartial.Authority),
                StringComparison.Ordinal) ||
            !string.Equals(requestOrigin[0], allowedOrigin, StringComparison.Ordinal))
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }

        GoogleChallengeCreationResult challenge;

        try
        {
            challenge = await googleChallengeService.CreateAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            logger.LogError(
                "Google challenge creation failed. Request ID {RequestId}.",
                HttpContext.TraceIdentifier);

            return Problem(
                title: "Unable to create a Google sign-in challenge.",
                statusCode: StatusCodes.Status500InternalServerError);
        }

        Response.Cookies.Append(
            GoogleChallengeCookieName,
            challenge.BrowserBindingValue,
            new CookieOptions
            {
                HttpOnly = true,
                Secure = true,
                SameSite = SameSiteMode.Strict,
                Path = "/",
                Expires = challenge.ExpiresAtUtc
            });

        return Ok(new GoogleChallengeResponse
        {
            Nonce = challenge.Nonce,
            ExpiresAtUtc = challenge.ExpiresAtUtc
        });
    }
}
