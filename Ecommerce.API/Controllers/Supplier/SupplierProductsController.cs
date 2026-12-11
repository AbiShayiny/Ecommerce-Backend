using Ecommerce_Backend.Application.DTOs.Product;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Product;
using Ecommerce_Backend.Domain.Constants;
using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Ecommerce_Backend.Controllers.Supplier;

[ApiController]
[Authorize(Roles = UserRoles.Supplier)]
[Route("api/supplier/products")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class SupplierProductsController(
    IProductService products,
    IValidator<CreateProductRequest> validator,
    ILogger<SupplierProductsController> logger) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<SupplierProductPageResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status500InternalServerError)]
    public async Task<ActionResult<SupplierProductPageResponse>> List(
        [FromQuery] SupplierProductListQuery query,
        [FromServices] IValidator<SupplierProductListQuery> queryValidator,
        CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "private, no-store";
        var account = HttpContext.Features.Get<AuthenticatedJwtAccount>();
        if (account is null)
        {
            return Unauthorized();
        }

        foreach (var field in new[] { "page", "pageSize", "search", "sort", "availability",
                     "categoryId", "status", "moderationStatus", "minPrice", "maxPrice",
                     "inStock", "createdFrom", "createdTo" })
        {
            if (Request.Query.TryGetValue(field, out var values) &&
                (values.Count != 1 || (field != "search" && string.IsNullOrWhiteSpace(values[0])) ||
                 ((field is "status" or "moderationStatus") && values[0]!.Contains(','))))
            {
                ModelState.AddModelError(field, field == "search" ? "Supply at most one value." : "Supply one non-empty value.");
            }
        }

        var validation = await queryValidator.ValidateAsync(query, cancellationToken);
        foreach (var error in validation.Errors)
        {
            ModelState.AddModelError(error.PropertyName, error.ErrorMessage);
        }

        if (!ModelState.IsValid)
        {
            return ValidationProblem(ModelState);
        }

        try
        {
            var page = await products.ListOwnedProductsAsync(account, query, cancellationToken);
            return page is null ? Forbid() : Ok(page);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception) when (IsTemporaryPersistenceFailure(exception))
        {
            logger.LogWarning(exception, "Temporary persistence failure while listing Supplier Products.");
            return Problem(statusCode: 503, title: "Product listing is temporarily unavailable.");
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Failed to list Supplier Products.");
            return Problem(statusCode: 500, title: "Products could not be listed.");
        }
    }

    [HttpGet("{productId:int}")]
    [ProducesResponseType<SupplierProductDetailResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status500InternalServerError)]
    public async Task<ActionResult<SupplierProductDetailResponse>> GetById(
        int productId, CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "private, no-store";
        var account = HttpContext.Features.Get<AuthenticatedJwtAccount>();
        if (account is null)
        {
            return Unauthorized();
        }

        if (productId <= 0)
        {
            return Problem(statusCode: 400, title: "Product ID must be positive.");
        }

        try
        {
            var result = await products.GetOwnedDetailAsync(productId, account, cancellationToken);
            return result.Status switch
            {
                SupplierProductDetailStatus.Found when result.Product is { } product => Ok(product),
                SupplierProductDetailStatus.Forbidden => Forbid(),
                SupplierProductDetailStatus.NotFound => Problem(statusCode: 404, title: "Product not found."),
                _ => throw new InvalidOperationException("Unexpected Supplier Product detail result.")
            };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception) when (IsTemporaryPersistenceFailure(exception))
        {
            logger.LogWarning(exception, "Temporary persistence failure while reading Supplier Product details.");
            return Problem(statusCode: 503, title: "Product details are temporarily unavailable.");
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Failed to read Supplier Product details.");
            return Problem(statusCode: 500, title: "Product details could not be retrieved.");
        }
    }

    [HttpPut("{productId:int}/publish")]
    [ProducesResponseType<SupplierProductStateResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status500InternalServerError)]
    public async Task<ActionResult<SupplierProductStateResponse>> Publish(
        int productId, CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "private, no-store";
        var account = HttpContext.Features.Get<AuthenticatedJwtAccount>();
        if (account is null)
        {
            return Unauthorized();
        }

        if (!await ValidateStateRequestAsync(productId, cancellationToken))
        {
            return ValidationProblem(ModelState);
        }

        try
        {
            var result = await products.PublishOwnedAsync(productId, account, cancellationToken);
            return result.Status switch
            {
                PublishProductStatus.Published when result.Product is { } product => Ok(product),
                PublishProductStatus.Forbidden => Forbid(),
                PublishProductStatus.NotFound => Problem(statusCode: 404, title: "Product not found."),
                PublishProductStatus.ProductSuspended => UpdateConflict("ProductSuspended", "This Product is suspended."),
                PublishProductStatus.PublicationRequirementsNotMet => UpdateConflict(
                    "PublicationRequirementsNotMet", "The Product does not meet publication requirements."),
                PublishProductStatus.InvalidPublicationTransition => UpdateConflict(
                    "InvalidPublicationTransition", "The Product cannot transition to Published."),
                _ => throw new InvalidOperationException("Unexpected Supplier Product publication result.")
            };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception) when (IsTemporaryPersistenceFailure(exception))
        {
            logger.LogWarning(exception, "Temporary persistence failure while publishing a Supplier Product.");
            return Problem(statusCode: 503, title: "Product publication is temporarily unavailable.");
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Failed to publish a Supplier Product.");
            return Problem(statusCode: 500, title: "Product publication failed.");
        }
    }

    [HttpPut("{productId:int}/deactivate")]
    [ProducesResponseType<SupplierProductStateResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status500InternalServerError)]
    public async Task<ActionResult<SupplierProductStateResponse>> Deactivate(
        int productId, CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "private, no-store";
        var account = HttpContext.Features.Get<AuthenticatedJwtAccount>();
        if (account is null)
        {
            return Unauthorized();
        }

        if (!await ValidateStateRequestAsync(productId, cancellationToken))
        {
            return ValidationProblem(ModelState);
        }

        try
        {
            var result = await products.DeactivateOwnedAsync(productId, account, cancellationToken);
            return result.Status switch
            {
                DeactivateProductStatus.Deactivated when result.Product is { } product => Ok(product),
                DeactivateProductStatus.Forbidden => Forbid(),
                DeactivateProductStatus.NotFound => Problem(statusCode: 404, title: "Product not found."),
                DeactivateProductStatus.InvalidPublicationTransition => UpdateConflict(
                    "InvalidPublicationTransition", "Only a published Product can be deactivated."),
                _ => throw new InvalidOperationException("Unexpected Supplier Product deactivation result.")
            };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception) when (IsTemporaryPersistenceFailure(exception))
        {
            logger.LogWarning(exception, "Temporary persistence failure while deactivating a Supplier Product.");
            return Problem(statusCode: 503, title: "Product deactivation is temporarily unavailable.");
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Failed to deactivate a Supplier Product.");
            return Problem(statusCode: 500, title: "Product deactivation failed.");
        }
    }

    private async Task<bool> ValidateStateRequestAsync(int productId, CancellationToken cancellationToken)
    {
        if (productId <= 0)
        {
            ModelState.AddModelError(nameof(productId), "Product ID must be positive.");
            return false;
        }

        if (Request.ContentLength > 0 || await Request.Body.ReadAsync(new byte[1].AsMemory(), cancellationToken) != 0)
        {
            ModelState.AddModelError("body", "The request body must be empty.");
            return false;
        }

        return true;
    }

    [HttpPut("{productId:int}")]
    [Consumes("application/json")]
    [ProducesResponseType<SupplierProductDetailResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status415UnsupportedMediaType)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status500InternalServerError)]
    public async Task<ActionResult<SupplierProductDetailResponse>> Update(
        int productId,
        [FromBody] UpdateProductRequest request,
        [FromServices] IValidator<UpdateProductRequest> updateValidator,
        CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "private, no-store";
        var account = HttpContext.Features.Get<AuthenticatedJwtAccount>();
        if (account is null)
        {
            return Unauthorized();
        }

        if (productId <= 0)
        {
            ModelState.AddModelError(nameof(productId), "Product ID must be positive.");
        }

        var validation = await updateValidator.ValidateAsync(request, cancellationToken);
        foreach (var error in validation.Errors)
        {
            ModelState.AddModelError(error.PropertyName, error.ErrorMessage);
        }

        if (!ModelState.IsValid)
        {
            return ValidationProblem(ModelState);
        }

        try
        {
            var result = await products.UpdateOwnedAsync(productId, account, request, cancellationToken);
            switch (result.Status)
            {
                case UpdateProductStatus.Updated when result.Product is { } product:
                    return Ok(product);
                case UpdateProductStatus.Forbidden:
                    return Forbid();
                case UpdateProductStatus.NotFound:
                    return Problem(statusCode: 404, title: "Product not found.");
                case UpdateProductStatus.InvalidCategory:
                    ModelState.AddModelError(nameof(request.CategoryId), "Select an active, eligible category.");
                    return ValidationProblem(ModelState);
                case UpdateProductStatus.StockChanged:
                    return UpdateConflict("StockChanged", "Product stock has changed.");
                case UpdateProductStatus.ProductSuspended:
                    return UpdateConflict("ProductSuspended", "This Product is suspended.");
                case UpdateProductStatus.PublicationRequirementsNotMet:
                    return UpdateConflict("PublicationRequirementsNotMet", "A published Product must have an approved image.");
                default:
                    throw new InvalidOperationException("Unexpected Product update result.");
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception) when (IsTemporaryPersistenceFailure(exception))
        {
            logger.LogWarning(exception, "Temporary persistence failure while updating a Supplier Product.");
            return Problem(statusCode: 503, title: "Product update is temporarily unavailable.");
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Failed to update a Supplier Product.");
            return Problem(statusCode: 500, title: "Product update failed.");
        }
    }

    private ObjectResult UpdateConflict(string code, string title) =>
        Problem(statusCode: 409, title: title, extensions: new Dictionary<string, object?> { ["code"] = code });

    [HttpPost]
    [Consumes("application/json")]
    [ProducesResponseType<SupplierProductDetailResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status415UnsupportedMediaType)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status500InternalServerError)]
    public async Task<ActionResult<SupplierProductDetailResponse>> Create(
        [FromBody] CreateProductRequest request, CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "private, no-store";
        var account = HttpContext.Features.Get<AuthenticatedJwtAccount>();
        if (account is null)
        {
            return Unauthorized();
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

        try
        {
            var result = await products.CreateDraftAsync(account, request, cancellationToken);
            switch (result.Status)
            {
                case CreateProductDraftStatus.Created when result.Product is { } product:
                    return Created($"{Request.PathBase}/api/supplier/products/{product.Id}", product);
                case CreateProductDraftStatus.Forbidden:
                    return Forbid();
                case CreateProductDraftStatus.InvalidCategory:
                    ModelState.AddModelError(nameof(request.CategoryId), "Select an active, eligible category.");
                    return ValidationProblem(ModelState);
                default:
                    throw new InvalidOperationException("Unexpected Product draft creation result.");
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception) when (IsTemporaryPersistenceFailure(exception))
        {
            logger.LogWarning(exception, "Temporary persistence failure while creating a Product draft.");
            return Problem(statusCode: 503, title: "Product draft creation is temporarily unavailable.");
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Failed to create a Product draft.");
            return Problem(statusCode: 500, title: "Product draft creation failed.");
        }
    }

    private static bool IsTemporaryPersistenceFailure(Exception exception) =>
        exception switch
        {
            SqlException { Number: -2 or 53 or 64 or 233 or 1205 or 1222 or 10053 or 10054 or 10060 } => true,
            DbUpdateException { InnerException: SqlException sql } => IsTemporaryPersistenceFailure(sql),
            InvalidOperationException { InnerException: SqlException sql } => IsTemporaryPersistenceFailure(sql),
            _ => false
        };
}
