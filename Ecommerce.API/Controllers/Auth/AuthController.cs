using Ecommerce_Backend.Application.DTOs.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Buyer;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Domain.Constants;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Cors;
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
    internal const string RefreshTokenRateLimitPolicy = "RefreshToken";
    internal const string LogoutRateLimitPolicy = "Logout";
    internal const string PasswordResetRateLimitPolicy = "PasswordReset";
    internal const string GoogleCorsPolicyName = "GoogleAuthAngular";
    internal const string GoogleChallengeCookieName = "__Host-google-challenge";
    private const string AllowedOriginKey = "GoogleAuth:AllowedOrigin";
    private const string AuthSessionAllowedOriginKey = "AuthSession:AllowedOrigin";
    private const string CsrfHeaderName = "X-CSRF-Protection";
    private const string RefreshCookieName = "__Host-refresh";
    private const string PasswordResetAcceptedMessage =
        "If an eligible account exists, password reset instructions will be sent.";

    [AllowAnonymous]
    [HttpPost("forgot-password")]
    [EnableRateLimiting(PasswordResetRateLimitPolicy)]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None, Order = -3000)]
    [ProducesResponseType<MessageResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<MessageResponse>> ForgotPassword(
        [FromBody] ForgotPasswordRequest request,
        [FromServices] IPasswordResetService passwordResetService,
        CancellationToken cancellationToken)
    {
        if (!Request.IsHttps)
        {
            return BadRequest();
        }

        try
        {
            var result = await passwordResetService.RequestAsync(request, cancellationToken);
            if (result == PasswordResetRequestResult.InvalidRequest)
            {
                return ValidationProblem(ModelState);
            }

            if (result == PasswordResetRequestResult.EmailUnavailable)
            {
                logger.LogWarning(
                    "Password reset email delivery was unavailable. Request ID {RequestId}.",
                    HttpContext.TraceIdentifier);
            }

            return Ok(new MessageResponse(PasswordResetAcceptedMessage));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception)
        {
            logger.LogError(
                "Password reset request failed unexpectedly. Request ID {RequestId}.",
                HttpContext.TraceIdentifier);
            return Problem(
                title: "Unable to complete the password reset request.",
                statusCode: StatusCodes.Status500InternalServerError);
        }
    }

    [AllowAnonymous]
    [HttpPost("reset-password")]
    [EnableRateLimiting(PasswordResetRateLimitPolicy)]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None, Order = -3000)]
    [ProducesResponseType<MessageResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<MessageResponse>> ResetPassword(
        [FromBody] ResetPasswordRequest request,
        [FromServices] IPasswordResetService passwordResetService,
        CancellationToken cancellationToken)
    {
        if (!Request.IsHttps)
        {
            return BadRequest();
        }

        try
        {
            var result = await passwordResetService.ResetAsync(request, cancellationToken);
            if (result == PasswordResetConfirmationResult.Succeeded)
            {
                return Ok(new MessageResponse("Password reset successfully. Please sign in again."));
            }

            if (result is PasswordResetConfirmationResult.InvalidToken or
                PasswordResetConfirmationResult.InvalidPassword)
            {
                return Problem(
                    title: "The reset link or password was not accepted.",
                    statusCode: StatusCodes.Status400BadRequest);
            }

            return Problem(
                title: "Unable to complete the password reset.",
                statusCode: StatusCodes.Status500InternalServerError);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception)
        {
            logger.LogError(
                "Password reset failed unexpectedly. Request ID {RequestId}.",
                HttpContext.TraceIdentifier);
            return Problem(
                title: "Unable to complete the password reset.",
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
            BuyerRegistrationStatus.InvalidRequest => InvalidBuyerRegistrationProblem()
        };
    }

    private void WriteRefreshCookie(string refreshCredential, DateTimeOffset expiresAtUtc)
    {
        WriteRefreshCookie(Response, refreshCredential, expiresAtUtc);
    }

    internal static void WriteRefreshCookie(HttpResponse response, string refreshCredential, DateTimeOffset expiresAtUtc)
    {
        response.Cookies.Append(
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
        return IsTrustedSessionRequest(Request, configuration);
    }

    internal static bool IsTrustedSessionRequest(HttpRequest request, IConfiguration configuration)
    {
        var csrf = request.Headers[CsrfHeaderName];
        return csrf.Count == 1 && string.Equals(csrf[0], "1", StringComparison.Ordinal) &&
            HasAllowedOrigin(request, configuration, AuthSessionAllowedOriginKey);
    }

    private bool HasAllowedOrigin(string configurationKey) => HasAllowedOrigin(Request, configuration, configurationKey);

    private static bool HasAllowedOrigin(HttpRequest request, IConfiguration configuration, string configurationKey)
    {
        var requestOrigin = request.Headers.Origin;

        if (requestOrigin.Count != 1)
        {
            return false;
        }

        var allowedOrigins = configurationKey == AuthSessionAllowedOriginKey
            ? new[]
            {
                configuration[configurationKey],
                "http://localhost:4200",
                "https://localhost:4200"
            }
            : new[] { configuration[configurationKey] };

        foreach (var allowedOrigin in allowedOrigins)
        {
            if (string.IsNullOrWhiteSpace(allowedOrigin) ||
                !Uri.TryCreate(allowedOrigin, UriKind.Absolute, out var origin) ||
                (origin.Scheme != Uri.UriSchemeHttp && origin.Scheme != Uri.UriSchemeHttps) ||
                string.IsNullOrEmpty(origin.Host) ||
                !string.IsNullOrEmpty(origin.UserInfo) ||
                !string.Equals(allowedOrigin, origin.GetLeftPart(UriPartial.Authority), StringComparison.Ordinal) ||
                !string.Equals(requestOrigin[0], allowedOrigin, StringComparison.Ordinal))
            {
                continue;
            }

            return true;
        }

        return false;
    }

    [AllowAnonymous]
    [HttpPost("google/sign-in")]
    [EnableCors(GoogleCorsPolicyName)]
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
    [EnableCors(GoogleCorsPolicyName)]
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
