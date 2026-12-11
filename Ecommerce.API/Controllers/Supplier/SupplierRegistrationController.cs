using Ecommerce_Backend.Application.DTOs.Auth;
using Ecommerce_Backend.Application.DTOs.Supplier;
using Ecommerce_Backend.Application.Services.Interfaces.Supplier;
using Ecommerce_Backend.Domain.Constants;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Ecommerce_Backend.Controllers.Supplier;

[ApiController]
[Route("api/supplier")]
public sealed class SupplierRegistrationController(
    ISupplierRegistrationService supplierRegistrationService,
    ILogger<SupplierRegistrationController> logger) : ControllerBase
{
    [AllowAnonymous]
    [HttpPost("register")]
    [ProducesResponseType<RegistrationResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status500InternalServerError)]
    public async Task<ActionResult<RegistrationResponse>> Register(
        [FromBody] SupplierRegistrationRequest request,
        CancellationToken cancellationToken)
    {
        SupplierRegistrationResult result;

        try
        {
            result = await supplierRegistrationService.RegisterAsync(request, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            logger.LogError(
                "Supplier registration failed unexpectedly. Request ID {RequestId}.",
                HttpContext.TraceIdentifier);

            return Problem(
                title: "Unable to complete supplier registration.",
                statusCode: StatusCodes.Status500InternalServerError);
        }

        return result.Status switch
        {
            SupplierRegistrationStatus.Succeeded => StatusCode(
                StatusCodes.Status201Created,
                new RegistrationResponse(
                    result.UserId!.Value,
                    UserRoles.Supplier,
                    "Supplier registration submitted for approval.")),
            SupplierRegistrationStatus.DuplicateEmail => Problem(
                title: "A user with this email address already exists.",
                statusCode: StatusCodes.Status409Conflict),
            SupplierRegistrationStatus.InvalidRequest => InvalidRegistrationProblem()
        };
    }

    private ActionResult<RegistrationResponse> InvalidRegistrationProblem()
    {
        ModelState.AddModelError(
            "registration",
            "The supplier registration request is invalid.");

        return ValidationProblem(ModelState);
    }
}
