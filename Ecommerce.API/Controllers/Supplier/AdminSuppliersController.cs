using Ecommerce_Backend.Application.DTOs.Supplier;
using Ecommerce_Backend.Application.Services.Interfaces.Supplier;
using Ecommerce_Backend.Configuration;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Domain.Entities.Supplier;
using FluentValidation;
using FluentValidation.Results;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Cors;
using Microsoft.AspNetCore.Mvc;

namespace Ecommerce_Backend.Controllers.Supplier;

[ApiController]
[Route("api/admin/suppliers")]
[Authorize(Roles = UserRoles.Admin)]
public sealed class AdminSuppliersController(
    ISupplierManagementService supplierManagementService,
    IValidator<RejectSupplierRequest> rejectValidator,
    IValidator<AdminSupplierListQuery> supplierListQueryValidator,
    ISupplierIdentityDocumentReviewService documentReviewService) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<AdminSupplierListResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<AdminSupplierListResponse>> GetAll(
        [FromQuery] AdminSupplierListQuery query,
        CancellationToken cancellationToken)
    {
        query.BusinessName = NormalizeSearch(query.BusinessName);
        query.AccountEmail = NormalizeSearch(query.AccountEmail);

        var validation = await supplierListQueryValidator.ValidateAsync(query, cancellationToken);
        if (!validation.IsValid)
        {
            foreach (var error in validation.Errors)
            {
                ModelState.AddModelError(error.PropertyName, error.ErrorMessage);
            }

            return ValidationProblem(ModelState);
        }

        return Ok(await supplierManagementService.GetAdminListAsync(query, cancellationToken));
    }

    [HttpGet("{id:int}")]
    [ProducesResponseType<AdminSupplierDetailsResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<AdminSupplierDetailsResponse>> GetById(
        int id,
        CancellationToken cancellationToken)
    {
        var supplier = await supplierManagementService.GetAdminDetailsAsync(id, cancellationToken);
        return supplier is null
            ? Problem(title: "Supplier not found.", statusCode: StatusCodes.Status404NotFound)
            : Ok(supplier);
    }

    [HttpGet("{id:int}/documents/{documentType}")]
    [EnableCors(AdminSupplierDocumentReviewCorsPolicy.Name)]
    [Produces("image/jpeg", "image/png")]
    [ProducesResponseType(typeof(FileStreamResult), StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> GetIdentityDocument(
        int id,
        string documentType,
        CancellationToken cancellationToken)
    {
        SetSecureDocumentHeaders();
        if (id <= 0)
        {
            return Problem(title: "Supplier not found.", statusCode: StatusCodes.Status404NotFound);
        }

        if (!TryParseDocumentType(documentType, out var parsedDocumentType))
        {
            return Problem(title: "Unsupported Supplier document type.", statusCode: StatusCodes.Status400BadRequest);
        }

        if (!TryGetReviewerId(out var reviewerAdminId))
        {
            return Unauthorized();
        }

        var result = await documentReviewService.RetrieveAsync(
            id, parsedDocumentType, reviewerAdminId, cancellationToken);
        return result.Outcome switch
        {
            SupplierIdentityDocumentReviewOutcome.Success
                when result.VerifiedContent is not null
                    && result.ContentType is "image/jpeg" or "image/png"
                    && result.FileName is not null => File(
                        new SupplierIdentityDocumentBufferStream(result.VerifiedContent),
                        result.ContentType,
                        result.FileName),
            SupplierIdentityDocumentReviewOutcome.NotFound => Problem(
                title: "Supplier document not found.", statusCode: StatusCodes.Status404NotFound),
            SupplierIdentityDocumentReviewOutcome.NotPassed => Problem(
                title: "Supplier document is not available for review.", statusCode: StatusCodes.Status409Conflict),
            SupplierIdentityDocumentReviewOutcome.AuditFailure => Problem(
                title: "Supplier document review could not be recorded.", statusCode: StatusCodes.Status503ServiceUnavailable),
            _ => Problem(
                title: "Supplier document could not be verified for review.", statusCode: StatusCodes.Status503ServiceUnavailable)
        };
    }

    [HttpGet("pending")]
    [ProducesResponseType<IReadOnlyList<SupplierManagementResponse>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<SupplierManagementResponse>>> GetPending(
        CancellationToken cancellationToken)
    {
        var suppliers = await supplierManagementService.GetPendingAsync(cancellationToken);
        return Ok(suppliers);
    }

    [HttpPost("{id:int}/approve")]
    [ProducesResponseType<SupplierManagementResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<SupplierManagementResponse>> Approve(
        int id, CancellationToken cancellationToken)
    {
        if (!ValidateId(id))
        {
            return ValidationProblem(ModelState);
        }

        if (!TryGetReviewerId(out var reviewerAdminId))
        {
            return Unauthorized();
        }

        var result = await supplierManagementService.ApproveAsync(id, reviewerAdminId, cancellationToken);
        return MapResult(result);
    }

    [HttpPost("{id:int}/reject")]
    [ProducesResponseType<SupplierManagementResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<SupplierManagementResponse>> Reject(
        int id, [FromBody] RejectSupplierRequest request, CancellationToken cancellationToken)
    {
        var validation = await rejectValidator.ValidateAsync(request, cancellationToken);
        if (!validation.IsValid)
        {
            return ValidationFailure(validation);
        }

        if (!ValidateId(id))
        {
            return ValidationProblem(ModelState);
        }

        if (!TryGetReviewerId(out var reviewerAdminId))
        {
            return Unauthorized();
        }

        var result = await supplierManagementService.RejectAsync(
            id, request.RejectionReason, reviewerAdminId, cancellationToken);
        return MapResult(result);
    }

    private bool TryGetReviewerId(out Guid reviewerAdminId)
    {
        var subject = User.FindFirst(JwtOptions.SubjectClaimType)?.Value;
        return Guid.TryParse(subject, out reviewerAdminId) && reviewerAdminId != Guid.Empty;
    }

    private bool ValidateId(int id)
    {
        if (id > 0)
        {
            return true;
        }

        ModelState.AddModelError(nameof(id), "Supplier ID must be a positive integer.");
        return false;
    }

    private ActionResult ValidationFailure(ValidationResult validation)
    {
        foreach (var error in validation.Errors)
        {
            ModelState.AddModelError(error.PropertyName, error.ErrorMessage);
        }

        return ValidationProblem(ModelState);
    }

    private ActionResult<SupplierManagementResponse> MapResult(SupplierManagementResult result)
    {
        return result.Outcome switch
        {
            SupplierManagementOutcome.Succeeded when result.Response is not null => Ok(result.Response),
            SupplierManagementOutcome.NotFound => Problem(
                title: "Supplier not found.", statusCode: StatusCodes.Status404NotFound),
            SupplierManagementOutcome.InvalidStatus => Problem(
                title: "The Supplier's approval status does not allow this operation.",
                statusCode: StatusCodes.Status409Conflict),
            SupplierManagementOutcome.ConcurrencyConflict => Problem(
                title: "The Supplier changed while this review was being saved. Refresh and submit a new decision.",
                statusCode: StatusCodes.Status409Conflict),
            SupplierManagementOutcome.DocumentsNotReady => Problem(
                title: "Both current NIC documents must pass verification and malware scanning before approval.",
                statusCode: StatusCodes.Status409Conflict),
            _ => throw new InvalidOperationException("Unsupported Supplier management result.")
        };
    }

    private static string? NormalizeSearch(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var trimmed = value.Trim();
        return trimmed.Length == 0 ? null : trimmed;
    }

    private static bool TryParseDocumentType(string? value, out SupplierIdentityDocumentType documentType)
    {
        if (string.Equals(value, nameof(SupplierIdentityDocumentType.NicFront), StringComparison.OrdinalIgnoreCase))
        {
            documentType = SupplierIdentityDocumentType.NicFront;
            return true;
        }

        if (string.Equals(value, nameof(SupplierIdentityDocumentType.NicBack), StringComparison.OrdinalIgnoreCase))
        {
            documentType = SupplierIdentityDocumentType.NicBack;
            return true;
        }

        documentType = default;
        return false;
    }

    private void SetSecureDocumentHeaders()
    {
        Response.Headers.CacheControl = "no-store, no-cache, max-age=0";
        Response.Headers.Pragma = "no-cache";
        Response.Headers.Expires = "0";
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        Response.Headers["Content-Security-Policy"] = "sandbox";
        Response.Headers["Cross-Origin-Resource-Policy"] = "same-origin";
    }
}

public static class AdminSupplierDocumentReviewCorsPolicy
{
    public const string Name = "AdminSupplierDocumentReview";
}
