using Ecommerce_Backend.Application.DTOs.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Buyer;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Application.Validators.Auth;
using Ecommerce_Backend.Domain.Constants;
using FluentValidation;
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
    internal const string GoogleSignInRateLimitPolicy = "GoogleSignIn";
    internal const string PasswordLoginRateLimitPolicy = "PasswordLogin";
    internal const string PasswordResetRateLimitPolicy = "PasswordReset";
    internal const string PasswordResetConfirmRateLimitPolicy = "PasswordResetConfirm";
    internal const string RefreshTokenRateLimitPolicy = "RefreshToken";
    internal const string LogoutRateLimitPolicy = "Logout";
    internal const string GoogleChallengeCookieName = "__Host-google-challenge";
    private const string AllowedOriginKey = "GoogleAuth:AllowedOrigin";
    private const string AuthSessionAllowedOriginKey = "AuthSession:AllowedOrigin";
    private const string CsrfHeaderName = "X-CSRF-Protection";
    private const string RefreshCookieName = "__Host-refresh";

    [AllowAnonymous]
    [HttpPost("password-reset")]
    [EnableRateLimiting(PasswordResetRateLimitPolicy)]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None, Order = -3000)]
    [ProducesResponseType<PasswordResetResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<PasswordResetResponse>> RequestPasswordReset(
        [FromBody] PasswordResetRequest request,
        [FromServices] IValidator<PasswordResetRequest> validator,
        [FromServices] IPasswordResetRequestService passwordResetRequestService,
        CancellationToken cancellationToken)
    {
        if (!Request.IsHttps)
        {
            return BadRequest();
        }

        var validation = await validator.ValidateAsync(request, cancellationToken);
        if (!validation.IsValid)
        {
            foreach (var failure in validation.Errors)
            {
                ModelState.AddModelError(failure.PropertyName, failure.ErrorMessage);
            }

            return BadRequest(new ValidationProblemDetails(ModelState)
            {
                Status = StatusCodes.Status400BadRequest
            });
        }

        try
        {
            await passwordResetRequestService.RequestAsync(request.Email!, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            logger.LogWarning(
                "Password reset request failed unexpectedly; sensitive details omitted. Request ID {RequestId}.",
                HttpContext.TraceIdentifier);
        }

        return Ok(PasswordResetResponse.Generic());
    }

    [AllowAnonymous]
    [HttpPost("password-reset/confirm")]
    [EnableRateLimiting(PasswordResetConfirmRateLimitPolicy)]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None, Order = -3000)]
    [ProducesResponseType<PasswordResetConfirmResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status500InternalServerError)]
    public async Task<ActionResult<PasswordResetConfirmResponse>> ConfirmPasswordReset(
        [FromBody] PasswordResetConfirmRequest request,
        [FromServices] IValidator<PasswordResetConfirmRequest> validator,
        [FromServices] IPasswordResetConfirmationService passwordResetConfirmationService,
        CancellationToken cancellationToken)
    {
        if (!Request.IsHttps)
        {
            return BadRequest();
        }

        var validation = await validator.ValidateAsync(request, cancellationToken);
        if (!validation.IsValid)
        {
            foreach (var failure in validation.Errors)
            {
                ModelState.AddModelError(failure.PropertyName, failure.ErrorMessage);
            }

            return BadRequest(new ValidationProblemDetails(ModelState)
            {
                Status = StatusCodes.Status400BadRequest
            });
        }

        try
        {
            var result = await passwordResetConfirmationService.ConfirmAsync(
                request.Email!, request.Token!, request.NewPassword!, cancellationToken);

            return result.Status switch
            {
                PasswordResetConfirmationStatus.Succeeded => Ok(PasswordResetConfirmResponse.Success()),
                PasswordResetConfirmationStatus.InvalidReset => Problem(
                    title: "The password reset link is invalid or expired.",
                    statusCode: StatusCodes.Status400BadRequest),
                PasswordResetConfirmationStatus.PasswordRejected => Problem(
                    title: "The new password does not meet the password requirements.",
                    statusCode: StatusCodes.Status400BadRequest),
                _ => throw new InvalidOperationException("Unexpected password reset confirmation result.")
            };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            logger.LogError(
                "Password reset confirmation failed unexpectedly. Request ID {RequestId}.",
                HttpContext.TraceIdentifier);

            return Problem(
                title: "Unable to complete password reset.",
                statusCode: StatusCodes.Status500InternalServerError);
        }
    }

    [AllowAnonymous]
    [HttpPost("login")]
    [EnableRateLimiting(PasswordLoginRateLimitPolicy)]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None, Order = -3000)]
    [ProducesResponseType<LoginResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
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

        if (!IsTrustedSessionRequest())
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }

        PasswordLoginResult? result;

        try
        {
            result = await passwordLoginService.LoginAsync(request, cancellationToken);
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

        if (result is null)
        {
            return Problem(
                title: "Authentication failed.",
                statusCode: StatusCodes.Status401Unauthorized);
        }

        WriteRefreshCookie(result.RefreshCredential, result.RefreshExpiresAtUtc);
        return Ok(result.Response);
    }

    [AllowAnonymous]
    [HttpPost("refresh")]
    [EnableRateLimiting(RefreshTokenRateLimitPolicy)]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None, Order = -3000)]
    [ProducesResponseType<LoginResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status500InternalServerError)]
    public async Task<ActionResult<LoginResponse>> Refresh(
        [FromServices] IAuthSessionService authSessionService,
        [FromServices] IJwtTokenService jwtTokenService,
        CancellationToken cancellationToken)
    {
        if (!Request.IsHttps)
        {
            return BadRequest();
        }

        if (!IsTrustedSessionRequest())
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }

        try
        {
            var result = await authSessionService.RotateRefreshTokenAsync(
                Request.Cookies[RefreshCookieName], cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();

            if (result.Status is RefreshTokenRotationStatus.Rejected or RefreshTokenRotationStatus.ReuseDetected)
            {
                return Problem(
                    title: "Authentication failed.",
                    statusCode: StatusCodes.Status401Unauthorized);
            }

            if (result.Status != RefreshTokenRotationStatus.Rotated ||
                result.Credentials is not { } session ||
                string.IsNullOrWhiteSpace(session.RefreshCredential) ||
                session.AbsoluteExpiresAtUtc == default)
            {
                throw new InvalidOperationException("Refresh rotation returned an inconsistent result.");
            }

           var token = jwtTokenService.IssueAccessToken(
    session.UserId,
    session.Role,
    session.SessionId,
    session.TokenVersion);
            var response = new LoginResponse(
                session.UserId, session.Role, token.AccessToken, "Bearer", token.ExpiresInSeconds);

            WriteRefreshCookie(session.RefreshCredential, session.AbsoluteExpiresAtUtc);
            return Ok(response);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception)
        {
            logger.LogError(
                "Token refresh failed unexpectedly. Request ID {RequestId}.",
                HttpContext.TraceIdentifier);

            return Problem(
                title: "Unable to complete token refresh.",
                statusCode: StatusCodes.Status500InternalServerError);
        }
    }

    [AllowAnonymous]
    [HttpPost("logout")]
    [EnableRateLimiting(LogoutRateLimitPolicy)]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None, Order = -3000)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> Logout(
        [FromServices] IAuthSessionService authSessionService,
        CancellationToken cancellationToken)
    {
        if (!Request.IsHttps)
        {
            return BadRequest();
        }

        if (!IsTrustedSessionRequest())
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }

        try
        {
            await authSessionService.RevokeSessionAsync(
                Request.Cookies[RefreshCookieName], cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception)
        {
            logger.LogError(
                "Logout failed unexpectedly. Request ID {RequestId}.",
                HttpContext.TraceIdentifier);

            return Problem(
                title: "Unable to complete logout.",
                statusCode: StatusCodes.Status500InternalServerError);
        }

        Response.Cookies.Delete(RefreshCookieName, CreateRefreshCookieOptions());
        return NoContent();
    }

    [AllowAnonymous]
    [HttpPost("register/buyer")]
    [ProducesResponseType<RegistrationResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status500InternalServerError)]
    public async Task<ActionResult<RegistrationResponse>> RegisterBuyer(
        [FromBody] RegisterBuyerRequest request,
        [FromServices] IBuyerRegistrationService buyerRegistrationService,
        CancellationToken cancellationToken)
    {
        BuyerRegistrationResult result;

        try
        {
            result = await buyerRegistrationService.RegisterAsync(request, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            logger.LogError(
                "Buyer registration failed unexpectedly. Request ID {RequestId}.",
                HttpContext.TraceIdentifier);

            return Problem(
                title: "Unable to complete buyer registration.",
                statusCode: StatusCodes.Status500InternalServerError);
        }

        return result.Status switch
        {
            BuyerRegistrationStatus.Succeeded => StatusCode(
                StatusCodes.Status201Created,
                new RegistrationResponse(
                    result.UserId!.Value,
                    UserRoles.Buyer,
                    "Buyer registration completed successfully.")),
            BuyerRegistrationStatus.DuplicateEmail => Problem(
                title: "A user with this email address already exists.",
                statusCode: StatusCodes.Status409Conflict),
            BuyerRegistrationStatus.InvalidRequest => InvalidBuyerRegistrationProblem(),
            _ => throw new InvalidOperationException("Buyer registration returned an unexpected status.")
        };
    }

    private void WriteRefreshCookie(string refreshCredential, DateTimeOffset expiresAtUtc)
    {
        Response.Cookies.Append(
            RefreshCookieName, refreshCredential, CreateRefreshCookieOptions(expiresAtUtc));
    }

    private ActionResult<RegistrationResponse> InvalidBuyerRegistrationProblem()
    {
        ModelState.AddModelError(
            "registration",
            "The buyer registration request is invalid.");

        return ValidationProblem(ModelState);
    }

    private static CookieOptions CreateRefreshCookieOptions(DateTimeOffset? expiresAtUtc = null) =>
        new()
        {
            Secure = true,
            HttpOnly = true,
            SameSite = SameSiteMode.Strict,
            Path = "/",
            Expires = expiresAtUtc
        };

    private bool IsTrustedSessionRequest()
    {
        var csrf = Request.Headers[CsrfHeaderName];
        return csrf.Count == 1 && string.Equals(csrf[0], "1", StringComparison.Ordinal) &&
            HasAllowedOrigin(AuthSessionAllowedOriginKey);
    }

    private bool HasAllowedOrigin(string configurationKey)
    {
        var allowedOrigin = configuration[configurationKey];
        var requestOrigin = Request.Headers.Origin;

        return requestOrigin.Count == 1 &&
            Uri.TryCreate(allowedOrigin, UriKind.Absolute, out var origin) &&
            origin.Scheme == Uri.UriSchemeHttps &&
            !string.IsNullOrEmpty(origin.Host) &&
            string.IsNullOrEmpty(origin.UserInfo) &&
            string.Equals(allowedOrigin, origin.GetLeftPart(UriPartial.Authority), StringComparison.Ordinal) &&
            string.Equals(requestOrigin[0], allowedOrigin, StringComparison.Ordinal);
    }

    [AllowAnonymous]
    [HttpPost("google/sign-in")]
    [EnableRateLimiting(GoogleSignInRateLimitPolicy)]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None, Order = -3000)]
    [ProducesResponseType<LoginResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status500InternalServerError)]
    public async Task<ActionResult<LoginResponse>> GoogleSignIn(
        [FromBody] GoogleLoginRequest request,
        CancellationToken cancellationToken)
    {
        if (!Request.IsHttps)
        {
            return BadRequest();
        }

        if (!HasAllowedOrigin(AllowedOriginKey))
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }

        var browserBinding = Request.Cookies[GoogleChallengeCookieName];
        if (browserBinding is not null)
        {
            Response.Cookies.Delete(GoogleChallengeCookieName, CreateGoogleChallengeCookieOptions());
        }

        try
        {
            var signInService = HttpContext.RequestServices.GetRequiredService<IGoogleBuyerSignInService>();
            var result = await signInService.SignInAsync(request.Credential, browserBinding, cancellationToken);
            if (result is null)
            {
                return Problem(title: "Authentication failed.", statusCode: StatusCodes.Status401Unauthorized);
            }

            WriteRefreshCookie(result.RefreshCredential, result.RefreshExpiresAtUtc);
            return Ok(result.Response);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            logger.LogError(
                "Google sign-in failed unexpectedly. Request ID {RequestId}.",
                HttpContext.TraceIdentifier);

            return Problem(title: "Unable to complete sign-in.", statusCode: StatusCodes.Status500InternalServerError);
        }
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

        if (!HasAllowedOrigin(AllowedOriginKey))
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
            CreateGoogleChallengeCookieOptions(challenge.ExpiresAtUtc));

        return Ok(new GoogleChallengeResponse
        {
            Nonce = challenge.Nonce,
            ExpiresAtUtc = challenge.ExpiresAtUtc
        });
    }

    private static CookieOptions CreateGoogleChallengeCookieOptions(DateTimeOffset? expiresAtUtc = null) =>
        new()
        {
            HttpOnly = true,
            Secure = true,
            SameSite = SameSiteMode.Strict,
            Path = "/",
            Expires = expiresAtUtc
        };
}
