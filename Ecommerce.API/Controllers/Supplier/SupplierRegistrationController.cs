using Ecommerce_Backend.Application.DTOs.Supplier;
using Ecommerce_Backend.Application.Services.Implementations.Supplier;
using Ecommerce_Backend.Application.Services.Interfaces.Supplier;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using FluentValidation;

namespace Ecommerce_Backend.Controllers.Supplier;

[ApiController]
[Route("api/supplier")]
public sealed class SupplierRegistrationController(
    ISupplierRegistrationService registration,
    ISupplierReapplicationService reapplication,
    IValidator<ReapplySupplierRequest> reapplicationValidator,
    ILogger<SupplierRegistrationController> logger) : ControllerBase
{
    public const string RegistrationRateLimitPolicy = "supplier-registration";

    [HttpPost("register")]
    [AllowAnonymous]
    [Consumes("multipart/form-data")]
    [EnableRateLimiting(RegistrationRateLimitPolicy)]
    // Two 5 MiB files plus bounded multipart/profile overhead; content validation remains authoritative.
    [RequestSizeLimit(12 * 1024 * 1024)]
    [RequestFormLimits(MultipartBodyLengthLimit = 12 * 1024 * 1024)]
    public async Task<IActionResult> Register([FromForm] RegisterSupplierRequest request, CancellationToken ct)
    {
        if (!Request.IsHttps) return BadRequest();
        SupplierRegistrationResult result;
        try { result = await registration.RegisterAsync(request, ct); }
        catch (OperationCanceledException) { throw; }
        catch (Exception failure)
        {
            // Do not log the request, NIC data, passwords, keys or infrastructure exception messages.
            logger.LogError("Supplier registration failed. Request ID {RequestId}. Uncertain operation {OperationId}.",
                HttpContext.TraceIdentifier, failure.Data[SupplierRegistrationPersistence.UncertainCommitKey]);
            return Problem(title: "Registration could not be confirmed. Do not automatically retry.",
                statusCode: failure.Data.Contains(SupplierRegistrationPersistence.UncertainCommitKey) ? 503 : 500);
        }
        foreach (var field in result.Errors)
            foreach (var error in field.Value) ModelState.AddModelError(field.Key, error);
        return result.Outcome switch
        {
            SupplierRegistrationOutcome.Succeeded => StatusCode(201, new RegisterSupplierResponse()),
            SupplierRegistrationOutcome.InvalidRequest => ModelState.IsValid
                ? Problem(title: "Registration details were not accepted.", statusCode: 400) : ValidationProblem(ModelState),
            SupplierRegistrationOutcome.InvalidCategories => Problem(title: "Selected categories are not eligible.", statusCode: 400),
            SupplierRegistrationOutcome.InvalidDocuments => Problem(title: "Both valid NIC images are required.", statusCode: 400),
            SupplierRegistrationOutcome.Conflict => Problem(title: "Registration conflicts with an existing account or business.", statusCode: 409),
            SupplierRegistrationOutcome.Busy => Problem(title: "Registration is busy.", statusCode: 503),
            SupplierRegistrationOutcome.ReconciliationRequired => Problem(title: "Registration requires reconciliation.", statusCode: 503),
            _ => throw new InvalidOperationException("Unknown registration outcome.")
        };
    }

    [HttpPost("reapply")]
    [AllowAnonymous]
    [Consumes("multipart/form-data")]
    [EnableRateLimiting(SupplierAuthController.SupplierPasswordLoginRateLimitPolicy)]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    [RequestSizeLimit(12 * 1024 * 1024)]
    [RequestFormLimits(MultipartBodyLengthLimit = 12 * 1024 * 1024)]
    [ProducesResponseType<SupplierReapplicationResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> Reapply(
        [FromForm] ReapplySupplierRequest request,
        CancellationToken cancellationToken)
    {
        if (!Request.IsHttps)
        {
            return BadRequest();
        }

        var validation = await reapplicationValidator.ValidateAsync(request, cancellationToken);
        if (!validation.IsValid)
        {
            foreach (var error in validation.Errors)
            {
                ModelState.AddModelError(error.PropertyName, error.ErrorMessage);
            }

            return ValidationProblem(ModelState);
        }

        SupplierReapplicationResult result;
        try
        {
            result = await reapplication.ReapplyAsync(request, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception)
        {
            logger.LogError("Supplier reapplication failed. Request ID {RequestId}.", HttpContext.TraceIdentifier);
            return Problem(title: "Reapplication could not be completed.",
                statusCode: StatusCodes.Status503ServiceUnavailable);
        }

        foreach (var field in result.Errors)
        {
            foreach (var error in field.Value)
            {
                ModelState.AddModelError(field.Key, error);
            }
        }

        return result.Outcome switch
        {
            SupplierReapplicationOutcome.Accepted when result.Response is not null => Ok(result.Response),
            SupplierReapplicationOutcome.InvalidRequest => ModelState.IsValid
                ? Problem(title: "Reapplication details were not accepted.", statusCode: StatusCodes.Status400BadRequest)
                : ValidationProblem(ModelState),
            SupplierReapplicationOutcome.InvalidDocuments => Problem(
                title: "Replacement NIC documents were not accepted.", statusCode: StatusCodes.Status400BadRequest),
            SupplierReapplicationOutcome.InvalidCategories => Problem(
                title: "Selected categories are not eligible.", statusCode: StatusCodes.Status400BadRequest),
            SupplierReapplicationOutcome.InvalidCredentials => Problem(
                title: "Authentication failed.", statusCode: StatusCodes.Status401Unauthorized),
            SupplierReapplicationOutcome.IneligibleAccount => Problem(
                title: "The account is not eligible to reapply.", statusCode: StatusCodes.Status403Forbidden),
            SupplierReapplicationOutcome.InvalidStatus or SupplierReapplicationOutcome.Conflict => Problem(
                title: "The Supplier status changed or does not allow reapplication.",
                statusCode: StatusCodes.Status409Conflict),
            _ => Problem(title: "Reapplication is temporarily unavailable.",
                statusCode: StatusCodes.Status503ServiceUnavailable)
        };
    }
}
