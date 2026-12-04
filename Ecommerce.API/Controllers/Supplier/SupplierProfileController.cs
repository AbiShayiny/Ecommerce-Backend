using Ecommerce_Backend.Application.DTOs.Supplier;
using Ecommerce_Backend.Application.Services.Interfaces.Supplier;
using Ecommerce_Backend.Application.Validators.Supplier;
using Ecommerce_Backend.Configuration;
using Ecommerce_Backend.Domain.Constants;
using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Cors;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Net.Http.Headers;

namespace Ecommerce_Backend.Controllers.Supplier;

[ApiController]
[Route("api/supplier/profile")]
[Authorize(Roles = UserRoles.Supplier)]
[EnableCors(CorsPolicyName)]
public sealed class SupplierProfileController(
    ISupplierProfileService profileService,
    IValidator<UpdateSupplierProfileRequest> validator) : ControllerBase
{
    public const string CorsPolicyName = "SupplierProfileAngular";

    [HttpGet]
    [ProducesResponseType<SupplierProfileResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<SupplierProfileResponse>> Get(CancellationToken cancellationToken)
    {
        var result = await profileService.GetOwnProfileAsync(User, cancellationToken);
        if (result.Outcome == SupplierProfileOperationOutcome.Succeeded &&
            result.Profile is not null && result.RowVersion is not null)
        {
            SetETag(result.RowVersion);
            return Ok(result.Profile);
        }

        return MapFailure(result.Outcome);
    }

    [HttpPut]
    [ProducesResponseType<SupplierProfileResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status412PreconditionFailed)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status428PreconditionRequired)]
    public async Task<ActionResult<SupplierProfileResponse>> Put(
        [FromBody] UpdateSupplierProfileRequest request,
        CancellationToken cancellationToken)
    {
        if (!Request.Headers.TryGetValue(HeaderNames.IfMatch, out var headerValues) || headerValues.Count == 0)
        {
            return Problem(
                title: "The If-Match header is required.",
                statusCode: StatusCodes.Status428PreconditionRequired);
        }

        if (!TryParseRowVersion(headerValues, out var expectedRowVersion))
        {
            ModelState.AddModelError(HeaderNames.IfMatch,
                "If-Match must contain exactly one strong ETag with an eight-byte base64 RowVersion.");
            return ValidationProblem(ModelState);
        }

        var validation = await validator.ValidateAsync(request, cancellationToken);
        if (!validation.IsValid)
        {
            foreach (var error in validation.Errors)
            {
                ModelState.AddModelError(error.PropertyName, error.ErrorMessage);
            }

            return ValidationProblem(ModelState);
        }

        var result = await profileService.UpdateOwnProfileAsync(
            User, request, expectedRowVersion, cancellationToken);
        if (result.Outcome == SupplierProfileOperationOutcome.Succeeded &&
            result.Profile is not null && result.RowVersion is not null)
        {
            SetETag(result.RowVersion);
            return Ok(result.Profile);
        }

        return MapFailure(result.Outcome);
    }

    private void SetETag(byte[] rowVersion)
    {
        Response.Headers[HeaderNames.ETag] = $"\"{Convert.ToBase64String(rowVersion)}\"";
    }

    private static bool TryParseRowVersion(
        Microsoft.Extensions.Primitives.StringValues values,
        out byte[] rowVersion)
    {
        rowVersion = [];
        if (values.Count != 1 || string.IsNullOrWhiteSpace(values[0]))
        {
            return false;
        }

        var value = values[0]!.Trim();
        if (value.Contains(',', StringComparison.Ordinal) ||
            !EntityTagHeaderValue.TryParse(value, out var entityTag) ||
            entityTag.IsWeak)
        {
            return false;
        }

        var tag = entityTag.Tag.ToString();
        if (string.Equals(tag, "*", StringComparison.Ordinal) ||
            tag.Length < 2 || tag[0] != '"' || tag[^1] != '"')
        {
            return false;
        }

        try
        {
            var decoded = Convert.FromBase64String(tag[1..^1]);
            if (decoded.Length != 8 ||
                !string.Equals($"\"{Convert.ToBase64String(decoded)}\"", tag, StringComparison.Ordinal))
            {
                return false;
            }

            rowVersion = decoded;
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private ActionResult<SupplierProfileResponse> MapFailure(SupplierProfileOperationOutcome outcome) => outcome switch
    {
        SupplierProfileOperationOutcome.Unauthenticated => Unauthorized(),
        SupplierProfileOperationOutcome.AccessDenied => Forbid(),
        SupplierProfileOperationOutcome.NotFound => Problem(
            title: "Supplier profile not found.", statusCode: StatusCodes.Status404NotFound),
        SupplierProfileOperationOutcome.PreconditionFailed => Problem(
            title: "The Supplier profile changed since it was retrieved. Refresh the profile and retry.",
            statusCode: StatusCodes.Status412PreconditionFailed),
        _ => throw new InvalidOperationException("Unsupported Supplier profile operation outcome.")
    };
}
