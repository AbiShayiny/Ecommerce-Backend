using Ecommerce_Backend.Application.DTOs.Supplier;
using Ecommerce_Backend.Application.Services.Implementations.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Supplier;
using Ecommerce_Backend.Domain.Constants;
using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Net.Http.Headers;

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
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<SupplierCollectionInformationResponse>> Get(CancellationToken cancellationToken)
    {
        var account = HttpContext.Features.Get<AuthenticatedJwtAccount>();
        if (account is null || account.UserId == Guid.Empty) return Challenge();
        try
        {
            var current = await collectionInformation.GetAsync(account, cancellationToken);
            if (current is null) return Forbid();
            SetEtag(current.RowVersion);
            return Ok(current);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested &&
            SqlServerAvailability.IsUnavailable(exception is DbUpdateException { InnerException: { } cause } ? cause : exception))
        {
            logger.LogWarning("Supplier collection information read is temporarily unavailable.");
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
        if (!Request.Headers.TryGetValue(HeaderNames.IfMatch, out var headerValues) || headerValues.Count == 0)
            return Problem(title: "The If-Match header is required.", statusCode: StatusCodes.Status428PreconditionRequired);
        if (!TryParseRowVersion(headerValues, out var expectedRowVersion))
        {
            ModelState.AddModelError(HeaderNames.IfMatch, "If-Match must contain exactly one strong ETag with an eight-byte base64 RowVersion.");
            return ValidationProblem(ModelState);
        }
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
            var result = await collectionInformation.ReplaceAsync(account, normalized, expectedRowVersion, cancellationToken);
            if (result.Outcome == SupplierCollectionUpdateOutcome.Forbidden)
                return Forbid();
            if (result.Outcome == SupplierCollectionUpdateOutcome.Conflict)
                return Problem(title: "Collection information changed. Reload before updating.", statusCode: StatusCodes.Status412PreconditionFailed);
            SetEtag(result.Response!.RowVersion);
            return Ok(result.Response);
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

    private void SetEtag(byte[] rowVersion) => Response.Headers[HeaderNames.ETag] = $"\"{Convert.ToBase64String(rowVersion)}\"";

    private static bool TryParseRowVersion(Microsoft.Extensions.Primitives.StringValues values, out byte[] rowVersion)
    {
        rowVersion = [];
        if (values.Count != 1 || string.IsNullOrWhiteSpace(values[0])) return false;
        var value = values[0]!.Trim();
        if (value.Contains(',', StringComparison.Ordinal) || !EntityTagHeaderValue.TryParse(value, out var tag) || tag.IsWeak) return false;
        var token = tag.Tag.ToString();
        if (token == "*" || token.Length < 2 || token[0] != '"' || token[^1] != '"') return false;
        try
        {
            var bytes = Convert.FromBase64String(token[1..^1]);
            if (bytes.Length != 8 || $"\"{Convert.ToBase64String(bytes)}\"" != token) return false;
            rowVersion = bytes;
            return true;
        }
        catch (FormatException) { return false; }
    }
}
