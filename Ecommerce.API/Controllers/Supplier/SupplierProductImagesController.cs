using Ecommerce_Backend.Application.DTOs.Product;
using Ecommerce_Backend.Application.Services.Implementations.Auth;
using Ecommerce_Backend.Application.Services.Implementations.Product;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Product;
using Ecommerce_Backend.Configuration;
using Ecommerce_Backend.Domain.Constants;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using FluentValidation;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Net.Http.Headers;

namespace Ecommerce_Backend.Controllers.Supplier;

[ApiController]
[Authorize(Roles = UserRoles.Supplier)]
[Route("api/supplier/products")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class SupplierProductImagesController(
    IProductImageUploadService uploads,
    IProductImageDeletionService deletions,
    IProductImageReorderingService reorderings,
    ILogger<SupplierProductImagesController> logger) : ControllerBase
{
    private const int MaximumRequestBytes = 6 * 1024 * 1024;

    [HttpPost("{productId:int}/images")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(MaximumRequestBytes)]
    [RequestFormLimits(
        MultipartBodyLengthLimit = MaximumRequestBytes,
        MultipartHeadersCountLimit = 8,
        MultipartHeadersLengthLimit = 16 * 1024,
        KeyLengthLimit = 32,
        ValueCountLimit = 1,
        ValueLengthLimit = 1024)]
    [ProducesResponseType<SupplierProductImageResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status413PayloadTooLarge)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status415UnsupportedMediaType)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> Upload(int productId, CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "private, no-store";
        if (productId <= 0)
        {
            return Problem(statusCode: StatusCodes.Status400BadRequest, title: "Product ID must be positive.");
        }

        var account = HttpContext.Features.Get<AuthenticatedJwtAccount>();
        var sessionClaim = User.FindFirst(JwtOptions.SessionClaimType)?.Value;
        if (account is null || !Guid.TryParseExact(sessionClaim, "D", out var sessionId) || sessionId == Guid.Empty)
        {
            return Unauthorized();
        }

        try
        {
            var access = await uploads.CheckAccessAsync(
                productId, User, account, sessionId, cancellationToken);
            if (access.Status != ProductImageUploadStatus.Created)
            {
                return MapResult(access);
            }

            if (Request.ContentLength is > MaximumRequestBytes)
            {
                return Problem(statusCode: StatusCodes.Status413PayloadTooLarge, title: "The upload request is too large.");
            }

            if (!IsMultipartFormData(Request.ContentType))
            {
                return Problem(statusCode: StatusCodes.Status415UnsupportedMediaType, title: "Use multipart/form-data.");
            }

            if (Request.ContentLength == 0)
            {
                return Problem(statusCode: StatusCodes.Status400BadRequest, title: "An image file is required.");
            }

            IFormCollection form;
            try
            {
                form = await Request.ReadFormAsync(cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (BadHttpRequestException exception) when (exception.StatusCode == StatusCodes.Status413PayloadTooLarge)
            {
                return Problem(statusCode: StatusCodes.Status413PayloadTooLarge, title: "The upload request is too large.");
            }
            catch (InvalidDataException)
            {
                var statusCode = Request.ContentLength is > MaximumRequestBytes
                    ? StatusCodes.Status413PayloadTooLarge
                    : StatusCodes.Status400BadRequest;
                return Problem(statusCode: statusCode, title: "The multipart request is invalid.");
            }

            if (form.Keys.Count != 0 || form.Files.Count != 1 ||
                !string.Equals(form.Files[0].Name, "file", StringComparison.Ordinal))
            {
                return Problem(
                    statusCode: StatusCodes.Status400BadRequest,
                    title: "Supply exactly one image using the file field and no other form fields.");
            }

            var result = await uploads.UploadAsync(
                productId,
                User,
                account,
                sessionId,
                new UploadProductImageRequest { File = form.Files[0] },
                cancellationToken);
            return MapResult(result);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (ProductImagePersistenceOutcomeUnknownException)
        {
            return Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "The upload outcome could not be confirmed. Contact support before retrying.");
        }
        catch (Exception exception) when (
            exception is ProductImageStorageUnavailableException or ProductImageStorageCleanupException)
        {
            return Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: "Image storage is temporarily unavailable.");
        }
        catch (ProductImageStorageConflictException)
        {
            return ConflictProblem("ConcurrentUploadConflict", "The image upload conflicted with another operation.");
        }
        catch (ProductImageEncodedSizeExceededException)
        {
            return Problem(statusCode: StatusCodes.Status413PayloadTooLarge, title: "The image exceeds the 5 MiB limit.");
        }
        catch (DbUpdateConcurrencyException)
        {
            return ConflictProblem("ConcurrentUploadConflict", "The image upload conflicted with another operation.");
        }
        catch (Exception exception) when (GetSqlErrorNumber(exception) == 1205)
        {
            return ConflictProblem("ConcurrentUploadConflict", "The image upload conflicted with another operation.");
        }
        catch (Exception exception) when (IsTemporaryDatabaseFailure(exception))
        {
            logger.LogWarning("Product Image upload database dependency unavailable. Failure type {FailureType}.",
                exception.GetType().Name);
            return Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: "Product Image upload is temporarily unavailable.");
        }
        catch (Exception exception) when (IsRecognizedStorageFailure(exception))
        {
            logger.LogWarning("Product Image storage dependency unavailable. Failure type {FailureType}.",
                exception.GetType().Name);
            return Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: "Image storage is temporarily unavailable.");
        }
        catch (Exception exception)
        {
            logger.LogError("Product Image upload failed. Failure type {FailureType}.", exception.GetType().Name);
            return Problem(statusCode: StatusCodes.Status500InternalServerError, title: "The image upload failed.");
        }
    }

    [HttpDelete("{productId:int}/images/{imageId:int}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> Delete(int productId, int imageId, CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "private, no-store";
        if (productId <= 0 || imageId <= 0)
        {
            return Problem(statusCode: StatusCodes.Status400BadRequest, title: "Product and image IDs must be positive.");
        }

        var account = HttpContext.Features.Get<AuthenticatedJwtAccount>();
        var sessionClaim = User.FindFirst(JwtOptions.SessionClaimType)?.Value;
        if (account is null || !Guid.TryParseExact(sessionClaim, "D", out var sessionId) || sessionId == Guid.Empty)
        {
            return Unauthorized();
        }

        try
        {
            var result = await deletions.DeleteAsync(
                productId, imageId, User, account, sessionId, cancellationToken);
            return result.Status switch
            {
                ProductImageDeletionStatus.Deleted => NoContent(),
                ProductImageDeletionStatus.Unauthorized => Unauthorized(),
                ProductImageDeletionStatus.Forbidden => Forbid(),
                ProductImageDeletionStatus.NotFound => Problem(
                    statusCode: StatusCodes.Status404NotFound, title: "Product image not found."),
                ProductImageDeletionStatus.Conflict => ConflictProblem(
                    "ProductImageConflict", "The Product state does not allow this image to be deleted."),
                ProductImageDeletionStatus.DatabaseUnavailable => Problem(
                    statusCode: StatusCodes.Status503ServiceUnavailable,
                    title: "Product Image deletion is temporarily unavailable."),
                ProductImageDeletionStatus.PersistenceOutcomeUnknown => Problem(
                    statusCode: StatusCodes.Status503ServiceUnavailable,
                    title: "The deletion outcome could not be confirmed. Contact support before retrying."),
                _ => Problem(statusCode: StatusCodes.Status500InternalServerError, title: "The image deletion failed.")
            };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (ProductImageDeletionOutcomeUnknownException)
        {
            return Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "The deletion outcome could not be confirmed. Contact support before retrying.");
        }
        catch (DbUpdateConcurrencyException)
        {
            return ConflictProblem("ConcurrentImageMutation", "The Product images changed during deletion.");
        }
        catch (Exception exception) when (GetSqlErrorNumber(exception) == 1205)
        {
            return ConflictProblem("ConcurrentImageMutation", "The Product images changed during deletion.");
        }
        catch (Exception exception) when (IsTemporaryDatabaseFailure(exception))
        {
            logger.LogWarning("Product Image deletion database dependency unavailable. Failure type {FailureType}.",
                exception.GetType().Name);
            return Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "Product Image deletion is temporarily unavailable.");
        }
        catch (Exception exception)
        {
            logger.LogError("Product Image deletion failed. Failure type {FailureType}.", exception.GetType().Name);
            return Problem(statusCode: StatusCodes.Status500InternalServerError, title: "The image deletion failed.");
        }
    }

    [HttpPut("{productId:int}/images/order")]
    [Consumes("application/json")]
    [RequestSizeLimit(4096)]
    [ProducesResponseType<IReadOnlyList<SupplierProductImageResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status415UnsupportedMediaType)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> Reorder(
        int productId,
        [FromBody] ReorderProductImagesRequest? request,
        [FromServices] IValidator<ReorderProductImagesRequest> validator,
        CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "private, no-store";
        if (productId <= 0)
        {
            return Problem(statusCode: StatusCodes.Status400BadRequest, title: "Product ID must be positive.");
        }

        if (request is null)
        {
            return Problem(statusCode: StatusCodes.Status400BadRequest, title: "A JSON request body is required.");
        }

        var validation = await validator.ValidateAsync(request, cancellationToken);
        foreach (var error in validation.Errors)
        {
            ModelState.AddModelError(error.PropertyName, error.ErrorMessage);
        }

        if (!ModelState.IsValid)
        {
            return ValidationProblem(ModelState);
        }

        var account = HttpContext.Features.Get<AuthenticatedJwtAccount>();
        var sessionClaim = User.FindFirst(JwtOptions.SessionClaimType)?.Value;
        if (account is null || !Guid.TryParseExact(sessionClaim, "D", out var sessionId) || sessionId == Guid.Empty)
        {
            return Unauthorized();
        }

        try
        {
            var result = await reorderings.ReorderAsync(
                productId, User, account, sessionId, request, cancellationToken);
            return result.Status switch
            {
                ProductImageReorderingStatus.Reordered when result.Images is not null => Ok(result.Images),
                ProductImageReorderingStatus.InvalidRequest => Problem(
                    statusCode: StatusCodes.Status400BadRequest,
                    title: "The imageIds must describe a valid complete ordering."),
                ProductImageReorderingStatus.Unauthorized => Unauthorized(),
                ProductImageReorderingStatus.Forbidden => Forbid(),
                ProductImageReorderingStatus.NotFound => Problem(
                    statusCode: StatusCodes.Status404NotFound, title: "Product not found."),
                ProductImageReorderingStatus.Conflict => ConflictProblem(
                    "ProductImageOrderConflict", "The Product image collection or state changed."),
                ProductImageReorderingStatus.DatabaseUnavailable => Problem(
                    statusCode: StatusCodes.Status503ServiceUnavailable,
                    title: "Product Image ordering is temporarily unavailable."),
                _ => Problem(statusCode: StatusCodes.Status500InternalServerError,
                    title: "The Product images could not be reordered.")
            };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (ProductImageReorderOutcomeUnknownException)
        {
            return Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "The reorder outcome could not be confirmed. Retrieve the Product details before retrying.");
        }
        catch (DbUpdateConcurrencyException)
        {
            return ConflictProblem("ConcurrentImageMutation", "The Product images changed during reordering.");
        }
        catch (Exception exception) when (GetSqlErrorNumber(exception) == 1205)
        {
            return ConflictProblem("ConcurrentImageMutation", "The Product images changed during reordering.");
        }
        catch (Exception exception) when (IsTemporaryDatabaseFailure(exception))
        {
            logger.LogWarning("Product Image reorder database dependency unavailable. Failure type {FailureType}.",
                exception.GetType().Name);
            return Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "Product Image ordering is temporarily unavailable.");
        }
        catch (Exception exception)
        {
            logger.LogError("Product Image reorder failed. Failure type {FailureType}.", exception.GetType().Name);
            return Problem(statusCode: StatusCodes.Status500InternalServerError,
                title: "The Product images could not be reordered.");
        }
    }

    private IActionResult MapResult(ProductImageUploadResult result) => result.Status switch
    {
        ProductImageUploadStatus.Created when result.Image is not null => StatusCode(
            StatusCodes.Status201Created, result.Image),
        ProductImageUploadStatus.InvalidRequest => Problem(
            statusCode: StatusCodes.Status400BadRequest, title: "The image upload request is invalid."),
        ProductImageUploadStatus.InvalidImage => Problem(
            statusCode: StatusCodes.Status400BadRequest, title: "The image content was not accepted."),
        ProductImageUploadStatus.MaliciousContent => Problem(
            statusCode: StatusCodes.Status400BadRequest, title: "The image content was not accepted."),
        ProductImageUploadStatus.UnsupportedFormat => Problem(
            statusCode: StatusCodes.Status415UnsupportedMediaType, title: "Only JPEG and PNG images are supported."),
        ProductImageUploadStatus.TooLarge => Problem(
            statusCode: StatusCodes.Status413PayloadTooLarge, title: "The image exceeds the 5 MiB limit."),
        ProductImageUploadStatus.Unauthorized => Unauthorized(),
        ProductImageUploadStatus.Forbidden => Forbid(),
        ProductImageUploadStatus.NotFound => Problem(
            statusCode: StatusCodes.Status404NotFound, title: "Product not found."),
        ProductImageUploadStatus.Conflict => ConflictProblem(
            result.ConflictCode ?? "ProductImageConflict", ConflictTitle(result.ConflictCode)),
        ProductImageUploadStatus.ScannerUnavailable => Problem(
            statusCode: StatusCodes.Status503ServiceUnavailable, title: "Image scanning is temporarily unavailable."),
        ProductImageUploadStatus.ImageProcessingUnavailable => Problem(
            statusCode: StatusCodes.Status503ServiceUnavailable, title: "Image processing is temporarily unavailable."),
        ProductImageUploadStatus.StorageUnavailable => Problem(
            statusCode: StatusCodes.Status503ServiceUnavailable, title: "Image storage is temporarily unavailable."),
        ProductImageUploadStatus.DatabaseUnavailable => Problem(
            statusCode: StatusCodes.Status503ServiceUnavailable, title: "Product Image upload is temporarily unavailable."),
        ProductImageUploadStatus.PersistenceOutcomeUnknown => Problem(
            statusCode: StatusCodes.Status503ServiceUnavailable, title: "The upload outcome could not be confirmed."),
        _ => Problem(statusCode: StatusCodes.Status500InternalServerError, title: "The image upload failed.")
    };

    private ObjectResult ConflictProblem(string code, string title) =>
        Problem(statusCode: StatusCodes.Status409Conflict, title: title,
            extensions: new Dictionary<string, object?> { ["code"] = code });

    private static string ConflictTitle(string? code) => code switch
    {
        "ProductSuspended" => "Images cannot be added to a suspended Product.",
        "MaximumImagesReached" => "A Product can contain at most five images.",
        _ => "The Product state conflicts with this upload."
    };

    private static bool IsMultipartFormData(string? contentType) =>
        MediaTypeHeaderValue.TryParse(contentType, out var parsed) &&
        string.Equals(parsed.MediaType.Value, "multipart/form-data", StringComparison.OrdinalIgnoreCase) &&
        parsed.Boundary.HasValue && !string.IsNullOrEmpty(parsed.Boundary.Value);

    private static bool IsTemporaryDatabaseFailure(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (SqlServerAvailability.IsUnavailable(current))
            {
                return true;
            }
        }

        return false;
    }

    private static int? GetSqlErrorNumber(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is SqlException sql)
            {
                return sql.Number;
            }
        }

        return null;
    }

    private static bool IsRecognizedStorageFailure(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is UnauthorizedAccessException or DirectoryNotFoundException or DriveNotFoundException or FileNotFoundException)
            {
                return true;
            }

            if (current is IOException io)
            {
                var code = io.HResult & 0xffff;
                if (code is 2 or 3 or 21 or 23 or 32 or 33 or 53 or 64 or 112 or 121 or 995)
                {
                    return true;
                }
            }
        }

        return false;
    }
}
