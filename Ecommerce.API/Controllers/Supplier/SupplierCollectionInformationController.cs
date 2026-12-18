using Ecommerce_Backend.Application.DTOs.Supplier;
using Ecommerce_Backend.Application.Services.Implementations.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Supplier;
using Ecommerce_Backend.Domain.Constants;
using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Ecommerce_Backend.Controllers.Supplier;

[ApiController]
[Authorize(Roles = UserRoles.Supplier)]
[Route("api/supplier/collection-information")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class SupplierCollectionInformationController(
    ISupplierCollectionInformationService collectionInformation,
    IValidator<SupplierCollectionInformationRequest> validator,
    ILogger<SupplierCollectionInformationController> logger) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<SupplierCollectionInformationResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status500InternalServerError)]
    public async Task<ActionResult<SupplierCollectionInformationResponse>> Get(
        CancellationToken cancellationToken)
    {
        var account = HttpContext.Features.Get<AuthenticatedJwtAccount>();
        if (account is null || account.UserId == Guid.Empty)
        {
            return Challenge();
        }

        try
        {
            var details = await collectionInformation.GetAsync(account, cancellationToken);
            return details is null ? NotFound() : Ok(details);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested &&
            SqlServerAvailability.IsUnavailable(exception is DbUpdateException { InnerException: { } cause }
                ? cause
                : exception))
        {
            logger.LogWarning("Supplier collection information persistence is temporarily unavailable.");
            return Problem(statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "Supplier collection information is temporarily unavailable.");
        }
        catch (Exception)
        {
            logger.LogError("Supplier collection information read failed. Request ID {RequestId}.",
                HttpContext.TraceIdentifier);
            return Problem(statusCode: StatusCodes.Status500InternalServerError,
                title: "Unable to read supplier collection information.");
        }
    }

    [HttpPut]
    [ProducesResponseType<SupplierCollectionInformationResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status500InternalServerError)]
    public async Task<ActionResult<SupplierCollectionInformationResponse>> Replace(
        [FromBody] SupplierCollectionInformationRequest request, CancellationToken cancellationToken)
    {
        var account = HttpContext.Features.Get<AuthenticatedJwtAccount>();
        if (account is null || account.UserId == Guid.Empty)
        {
            return Challenge();
        }

        var normalized = request.Normalize();
        var validation = await validator.ValidateAsync(normalized, cancellationToken);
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
            var updated = await collectionInformation.ReplaceAsync(account, normalized, cancellationToken);
            return updated is null ? Forbid() : Ok(updated);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested &&
            SqlServerAvailability.IsUnavailable(exception is DbUpdateException { InnerException: { } cause }
                ? cause
                : exception))
        {
            logger.LogWarning("Supplier collection information persistence is temporarily unavailable.");
            return Problem(statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "Supplier collection information is temporarily unavailable.");
        }
        catch (Exception)
        {
            logger.LogError("Supplier collection information update failed. Request ID {RequestId}.",
                HttpContext.TraceIdentifier);
            return Problem(statusCode: StatusCodes.Status500InternalServerError,
                title: "Unable to update supplier collection information.");
        }
    }
}
