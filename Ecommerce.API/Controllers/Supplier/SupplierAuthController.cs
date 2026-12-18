using System.Diagnostics;
using Ecommerce_Backend.Application.DTOs.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Controllers.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Ecommerce_Backend.Controllers.Supplier;

[ApiController]
[Route("api/supplier")]
public sealed class SupplierAuthController(
    ISupplierLoginService supplierLoginService,
    ILogger<SupplierAuthController> logger,
    IConfiguration configuration) : ControllerBase
{
    internal const string SupplierPasswordLoginRateLimitPolicy = "SupplierPasswordLogin";

    [AllowAnonymous]
    [HttpPost("login")]
    [EnableRateLimiting(SupplierPasswordLoginRateLimitPolicy)]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    [ProducesResponseType<LoginResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<SupplierLoginPendingResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<SupplierLoginRejectionResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> Login(
        [FromBody] LoginRequest request, CancellationToken cancellationToken)
    {
        if (!Request.IsHttps)
        {
            return BadRequest();
        }

        if (!AuthController.IsTrustedSessionRequest(Request, configuration))
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }

        SupplierLoginResult result;
        try
        {
            result = await supplierLoginService.LoginAsync(request, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception)
        {
            logger.LogError(
                "Supplier password login failed unexpectedly. TraceId {TraceId}; RequestId {RequestId}.",
                Activity.Current?.Id ?? HttpContext.TraceIdentifier,
                HttpContext.TraceIdentifier);

            return Problem(
                title: "Unable to complete sign-in.",
                statusCode: StatusCodes.Status500InternalServerError);
        }

        void LogRejection(string reasonCode) => logger.LogWarning(
            "Supplier login rejected. ReasonCode {ReasonCode}; TraceId {TraceId}.",
            reasonCode,
            Activity.Current?.Id ?? HttpContext.TraceIdentifier);

        var diagnosticWasLogged = false;
        if (!string.IsNullOrWhiteSpace(result.DiagnosticReasonCode))
        {
            LogRejection(result.DiagnosticReasonCode);
            diagnosticWasLogged = true;
        }

        if (result.Outcome == SupplierLoginOutcome.Authenticated && result.LoginResponse is not null &&
            !string.IsNullOrWhiteSpace(result.RefreshCredential) && result.RefreshExpiresAtUtc is { } expires)
        {
            AuthController.WriteRefreshCookie(Response, result.RefreshCredential, expires);
            return Ok(result.LoginResponse);
        }

        return result.Outcome switch
        {
            SupplierLoginOutcome.Pending
                => StatusCode(StatusCodes.Status403Forbidden,
                    new SupplierLoginPendingResponse("Supplier account is pending approval.")),
            SupplierLoginOutcome.Rejected when !string.IsNullOrWhiteSpace(result.RejectionReason)
                => StatusCode(StatusCodes.Status403Forbidden,
                    new SupplierLoginRejectionResponse(
                        "Supplier account has been rejected.", result.RejectionReason)),
            _ => GenericAuthenticationFailure()
        };

        IActionResult GenericAuthenticationFailure()
        {
            if (!diagnosticWasLogged)
            {
                var reasonCode = result.Outcome switch
                {
                    SupplierLoginOutcome.InvalidCredentials => "UnclassifiedInvalidCredentials",
                    SupplierLoginOutcome.Rejected => "RejectedWithoutReason",
                    SupplierLoginOutcome.Authenticated => "IncompleteAuthenticatedResult",
                    _ => "UnsupportedLoginOutcome"
                };
                LogRejection(reasonCode);
            }

            return Problem(
                title: "Authentication failed.",
                statusCode: StatusCodes.Status401Unauthorized);
        }
    }
}
