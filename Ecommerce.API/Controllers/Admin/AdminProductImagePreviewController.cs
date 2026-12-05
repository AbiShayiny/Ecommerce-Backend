using Ecommerce_Backend.Application.Services.Interfaces.Admin;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Domain.Constants;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Ecommerce_Backend.Controllers.Admin;

[ApiController]
[Authorize(Roles = UserRoles.Admin)]
[Route("api/admin/products")]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
[ProducesResponseType(StatusCodes.Status403Forbidden)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class AdminProductImagePreviewController(
    IAdminProductImagePreviewService previews,
    ILogger<AdminProductImagePreviewController> logger) : ControllerBase
{
    [HttpGet("{productId:int}/images/{imageId:int}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> Preview(
        int productId,
        int imageId,
        CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";
        Response.Headers["X-Content-Type-Options"] = "nosniff";

        var admin = HttpContext.Features.Get<AuthenticatedJwtAccount>();
        if (admin is null)
        {
            return Challenge();
        }

        try
        {
            var result = await previews.RetrieveAsync(admin, productId, imageId, cancellationToken);
            if (result.Status == AdminProductImagePreviewStatus.Retrieved &&
                result.Content is not null && result.ContentType is "image/jpeg" or "image/png")
            {
                Response.Headers["Content-Disposition"] = "inline";
                return File(result.Content, result.ContentType, enableRangeProcessing: false);
            }

            if (result.Content is not null)
            {
                await result.Content.DisposeAsync();
            }

            switch (result.Status)
            {
                case AdminProductImagePreviewStatus.Unauthorized:
                    return Challenge();

                case AdminProductImagePreviewStatus.NotFound:
                    return Problem(statusCode: StatusCodes.Status404NotFound,
                        title: "Product image not found.");

                case AdminProductImagePreviewStatus.DatabaseUnavailable:
                case AdminProductImagePreviewStatus.StorageUnavailable:
                    return Problem(statusCode: StatusCodes.Status503ServiceUnavailable,
                        title: "Product image preview is temporarily unavailable.");

                case AdminProductImagePreviewStatus.StoredContentInvalid:
                case AdminProductImagePreviewStatus.Failed:
                default:
                    logger.LogError(
                        "Admin Product Image preview could not be completed. Status {Status}.",
                        result.Status);
                    return Problem(statusCode: StatusCodes.Status500InternalServerError,
                        title: "Product image preview could not be retrieved.");
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception failure)
        {
            logger.LogError(
                "Unexpected Admin Product Image preview response failure. Failure type {FailureType}.",
                failure.GetType().Name);
            return Problem(statusCode: StatusCodes.Status500InternalServerError,
                title: "Product image preview could not be retrieved.");
        }
    }
}
