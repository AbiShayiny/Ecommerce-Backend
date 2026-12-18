using Ecommerce_Backend.Application.DTOs.Product;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Product;
using Ecommerce_Backend.Application.Services.Interfaces.Supplier;
using Ecommerce_Backend.Domain.Constants;
using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Ecommerce_Backend.Controllers.Supplier;

[ApiController]
[Authorize(Roles = UserRoles.Supplier)]
[Route("api/supplier/products")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class SupplierProductImagesController(
    IProductImageService images,
    ISupplierIdentityDocumentStorage storage,
    IValidator<UploadProductImageRequest> uploadValidator,
    IValidator<ReorderProductImagesRequest> reorderValidator,
    ILogger<SupplierProductImagesController> logger) : ControllerBase
{
    [HttpPost("{productId:int}/images")]
    [Consumes("multipart/form-data")]
    [ProducesResponseType<SupplierProductImageResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<SupplierProductImageResponse>> Upload(
        int productId, [FromForm] UploadProductImageRequest request, CancellationToken cancellationToken)
    {
        var account = HttpContext.Features.Get<AuthenticatedJwtAccount>();
        if (account is null) return Unauthorized();
        if (productId <= 0) return Problem(statusCode: 400, title: "Product ID must be positive.");

        var validation = await uploadValidator.ValidateAsync(request, cancellationToken);
        if (!validation.IsValid)
        {
            foreach (var error in validation.Errors) ModelState.AddModelError(error.PropertyName, error.ErrorMessage);
            return ValidationProblem(ModelState);
        }

        try
        {
            var result = await images.UploadImageAsync(productId, account, request, cancellationToken);
            return result.Status switch
            {
                ProductImageUploadStatus.Uploaded when result.Image is { } image =>
                    Created(image.ImageUrl, image),
                ProductImageUploadStatus.Forbidden => Forbid(),
                ProductImageUploadStatus.NotFound => Problem(statusCode: 404, title: "Product not found."),
                ProductImageUploadStatus.LimitReached => Problem(statusCode: 409, title: "A Product can contain at most five images."),
                ProductImageUploadStatus.InvalidFile => Problem(statusCode: 400, title: "The image content is invalid or unsupported."),
                _ => throw new InvalidOperationException("Unexpected product image upload result.")
            };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception exception)
        {
            logger.LogError(exception, "Failed to upload Product image for Product {ProductId}.", productId);
            return Problem(statusCode: 500, title: "Product image upload failed.");
        }
    }

    [HttpDelete("{productId:int}/images/{imageId:int}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Delete(int productId, int imageId, CancellationToken cancellationToken)
    {
        var account = HttpContext.Features.Get<AuthenticatedJwtAccount>();
        if (account is null) return Unauthorized();
        if (productId <= 0 || imageId <= 0) return Problem(statusCode: 400, title: "Product and image IDs must be positive.");

        var result = await images.DeleteImageAsync(productId, imageId, account, cancellationToken);
        return result.Status switch
        {
            ProductImageMutationStatus.Updated => NoContent(),
            ProductImageMutationStatus.Forbidden => Forbid(),
            ProductImageMutationStatus.NotFound => Problem(statusCode: 404, title: "Product or image not found."),
            ProductImageMutationStatus.InvalidOperation => Problem(statusCode: 409, title: "The image cannot be deleted in the current Product state."),
            _ => Problem(statusCode: 500, title: "Product image deletion failed.")
        };
    }

    [HttpPut("{productId:int}/images/order")]
    [Consumes("application/json")]
    [ProducesResponseType<SupplierProductImageResponse[]>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<IReadOnlyList<SupplierProductImageResponse>>> Reorder(
        int productId, [FromBody] ReorderProductImagesRequest request, CancellationToken cancellationToken)
    {
        var account = HttpContext.Features.Get<AuthenticatedJwtAccount>();
        if (account is null) return Unauthorized();
        if (productId <= 0) return Problem(statusCode: 400, title: "Product ID must be positive.");

        var validation = await reorderValidator.ValidateAsync(request, cancellationToken);
        if (!validation.IsValid)
        {
            foreach (var error in validation.Errors) ModelState.AddModelError(error.PropertyName, error.ErrorMessage);
            return ValidationProblem(ModelState);
        }

        var result = await images.ReorderImagesAsync(productId, request, account, cancellationToken);
        return result.Status switch
        {
            ProductImageMutationStatus.Updated when result.Images is { } values => Ok(values),
            ProductImageMutationStatus.Forbidden => Forbid(),
            ProductImageMutationStatus.NotFound => Problem(statusCode: 404, title: "Product not found."),
            ProductImageMutationStatus.InvalidOperation => Problem(statusCode: 409, title: "The image order does not match the Product images."),
            _ => Problem(statusCode: 500, title: "Product image ordering failed.")
        };
    }

    [HttpGet("{productId:int}/images/{imageId:int}")]
    [Produces("image/jpeg", "image/png")]
    public async Task<IActionResult> Get(int productId, int imageId, CancellationToken cancellationToken)
    {
        var account = HttpContext.Features.Get<AuthenticatedJwtAccount>();
        if (account is null) return Unauthorized();
        var result = await images.GetOwnedImageAsync(productId, imageId, account, cancellationToken);
        if (result.Status == ProductImageReadStatus.Forbidden) return Forbid();
        if (result.Status != ProductImageReadStatus.Found || result.StorageKey is null) return NotFound();
        return await OpenImageAsync(result.StorageKey, cancellationToken);
    }

    private async Task<IActionResult> OpenImageAsync(string storageKey, CancellationToken cancellationToken)
    {
        try
        {
            var stream = await storage.OpenReadAsync(storageKey, cancellationToken);
            var contentType = await DetectContentTypeAsync(stream, cancellationToken);
            if (contentType is null)
            {
                await stream.DisposeAsync();
                return NotFound();
            }

            if (stream.CanSeek) stream.Position = 0;
            return File(stream, contentType);
        }
        catch (FileNotFoundException) { return NotFound(); }
        catch (DirectoryNotFoundException) { return NotFound(); }
    }

    internal static async Task<string?> DetectContentTypeAsync(Stream stream, CancellationToken cancellationToken)
    {
        var header = new byte[8];
        var read = 0;
        while (read < header.Length)
        {
            var count = await stream.ReadAsync(header.AsMemory(read, header.Length - read), cancellationToken);
            if (count == 0) break;
            read += count;
        }
        if (stream.CanSeek) stream.Position = 0;
        if (read >= 3 && header[0] == 0xff && header[1] == 0xd8 && header[2] == 0xff) return "image/jpeg";
        if (read == 8 && header.SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 })) return "image/png";
        return null;
    }
}
