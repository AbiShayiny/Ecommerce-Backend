using Ecommerce_Backend.Application.DTOs.Product;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Product;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Domain.Enums.Product;
using Ecommerce_Backend.Controllers.Supplier;
using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Ecommerce_Backend.Controllers.Admin;

[ApiController]
[Authorize(Roles = UserRoles.Admin)]
[Route("api/admin/product-images")]
[Route("api/admin/products/images")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class AdminProductImagesController(
    IProductImageModerationService moderation,
    IValidator<AdminProductImageListQuery> queryValidator,
    IValidator<AdminProductImageModerationRequest> moderationValidator,
    Ecommerce_Backend.Application.Services.Interfaces.Supplier.ISupplierIdentityDocumentStorage storage,
    ILogger<AdminProductImagesController> logger) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<AdminProductImagePageResponse>> List(
        [FromQuery] AdminProductImageListQuery query, CancellationToken cancellationToken)
    {
        var validation = await queryValidator.ValidateAsync(query, cancellationToken);
        foreach (var error in validation.Errors) ModelState.AddModelError(error.PropertyName, error.ErrorMessage);
        if (!ModelState.IsValid) return ValidationProblem(ModelState);
        return Ok(await moderation.ListAsync(query, cancellationToken));
    }

    [HttpGet("pending")]
    public Task<ActionResult<AdminProductImagePageResponse>> Pending(
        [FromQuery] AdminProductImageListQuery query, CancellationToken cancellationToken)
    {
        var pendingQuery = new AdminProductImageListQuery
        {
            Page = query.Page,
            PageSize = query.PageSize,
            ProductId = query.ProductId,
            Search = query.Search,
            Status = ProductImageModerationStatus.Pending
        };
        return List(pendingQuery, cancellationToken);
    }

    [HttpGet("{imageId:int}")]
    public Task<IActionResult> Preview(int imageId, CancellationToken cancellationToken) =>
        OpenPreviewAsync(imageId, null, cancellationToken);

    [HttpGet("{productId:int}/images/{imageId:int}")]
    public Task<IActionResult> PreviewForProduct(int productId, int imageId, CancellationToken cancellationToken) =>
        OpenPreviewAsync(imageId, productId, cancellationToken);

    [HttpPut("{imageId:int}/moderation-status")]
    public Task<ActionResult<AdminProductImageModerationResponse>> Moderate(
        int imageId, [FromBody] AdminProductImageModerationRequest request,
        CancellationToken cancellationToken) => ModerateCore(imageId, null, request, cancellationToken);

    [HttpPut("{productId:int}/images/{imageId:int}/moderation-status")]
    public Task<ActionResult<AdminProductImageModerationResponse>> ModerateForProduct(
        int productId, int imageId, [FromBody] AdminProductImageModerationRequest request,
        CancellationToken cancellationToken) => ModerateCore(imageId, productId, request, cancellationToken);

    [HttpGet("{imageId:int}/history")]
    public async Task<ActionResult<IReadOnlyList<ProductImageModerationHistoryResponse>>> History(
        int imageId, CancellationToken cancellationToken)
    {
        if (imageId <= 0) return NotFound();
        var history = await moderation.GetHistoryAsync(imageId, cancellationToken);
        return history is null ? NotFound() : Ok(history);
    }

    private async Task<ActionResult<AdminProductImageModerationResponse>> ModerateCore(
        int imageId, int? productId, AdminProductImageModerationRequest request,
        CancellationToken cancellationToken)
    {
        if (imageId <= 0 || productId is <= 0) return NotFound();
        var validation = await moderationValidator.ValidateAsync(request, cancellationToken);
        foreach (var error in validation.Errors) ModelState.AddModelError(error.PropertyName, error.ErrorMessage);
        if (!ModelState.IsValid) return ValidationProblem(ModelState);

        var actor = HttpContext.Features.Get<AuthenticatedJwtAccount>();
        if (actor is null) return Unauthorized();
        var status = Enum.Parse<ProductImageModerationStatus>(request.ModerationStatus!, true);
        var result = await moderation.ModerateAsync(imageId, productId, actor.UserId, status,
            request.RejectionReason, cancellationToken);
        return result.Status switch
        {
            ProductImageModerationMutationStatus.Updated when result.Image is { } image => Ok(image),
            ProductImageModerationMutationStatus.NotFound => NotFound(),
            ProductImageModerationMutationStatus.InvalidTransition => Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "The image cannot transition from its current moderation status."),
            _ => Problem(statusCode: 500, title: "Image moderation failed.")
        };
    }

    private async Task<IActionResult> OpenPreviewAsync(
        int imageId, int? productId, CancellationToken cancellationToken)
    {
        if (imageId <= 0 || productId is <= 0) return NotFound();
        var result = await moderation.GetPreviewAsync(imageId, productId, cancellationToken);
        if (result.Status != ProductImageModerationReadStatus.Found || result.StorageKey is null)
            return NotFound();

        try
        {
            var stream = await storage.OpenReadAsync(result.StorageKey, cancellationToken);
            var contentType = await SupplierProductImagesController.DetectContentTypeAsync(stream, cancellationToken);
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
        catch (Exception exception)
        {
            logger.LogError(exception, "Failed to preview Product image {ImageId}.", imageId);
            return Problem(statusCode: 500, title: "Product image preview failed.");
        }
    }
}
