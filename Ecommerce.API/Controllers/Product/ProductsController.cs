using Ecommerce_Backend.Application.DTOs.Product;
using Ecommerce_Backend.Application.Services.Interfaces.Product;
using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;

namespace Ecommerce_Backend.Controllers.Product;

[ApiController]
[AllowAnonymous]
[Route("api/products")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class ProductsController(
    IProductService products,
    IValidator<ProductListQuery> validator,
    ILogger<ProductsController> logger) : ControllerBase
{
    [HttpGet("{productId:int}")]
    [ProducesResponseType<ProductDetailResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status500InternalServerError)]
    public async Task<ActionResult<ProductDetailResponse>> GetById(int productId, CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";
        if (productId <= 0)
        {
            return Problem(statusCode: 400, title: "Product ID must be positive.");
        }

        try
        {
            var product = await products.GetPublicDetailAsync(productId, cancellationToken);
            return product is null ? Problem(statusCode: 404, title: "Product not found.") : Ok(product);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (SqlException exception) when (IsTemporaryPersistenceFailure(exception))
        {
            logger.LogWarning(exception, "Temporary persistence failure while reading public Product details.");
            return Problem(statusCode: 503, title: "Product details are temporarily unavailable.");
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Failed to read public Product details.");
            return Problem(statusCode: 500, title: "Product details could not be retrieved.");
        }
    }

    [HttpGet]
    [ProducesResponseType<ProductPageResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status500InternalServerError)]
    public async Task<ActionResult<ProductPageResponse>> List(
        [FromQuery] ProductListQuery query, CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";
        foreach (var field in new[] { "page", "pageSize", "search", "categoryId", "minPrice", "maxPrice", "sort" })
        {
            if (Request.Query.TryGetValue(field, out var values) &&
                (values.Count != 1 || (field != "search" && string.IsNullOrWhiteSpace(values[0]))))
            {
                ModelState.AddModelError(field, field == "search" ? "Supply at most one value." : "Supply one non-empty value.");
            }
        }

        var validation = await validator.ValidateAsync(query, cancellationToken);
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
            return Ok(await products.ListPublishedAsync(query, cancellationToken));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (SqlException exception) when (IsTemporaryPersistenceFailure(exception))
        {
            logger.LogWarning(exception, "Temporary persistence failure while reading the public catalogue.");
            return Problem(statusCode: 503, title: "The Product catalogue is temporarily unavailable.");
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Failed to read the public catalogue.");
            return Problem(statusCode: 500, title: "The Product catalogue could not be retrieved.");
        }
    }

    private static bool IsTemporaryPersistenceFailure(SqlException exception) =>
        exception.Number is -2 or 53 or 64 or 233 or 1205 or 1222 or 10053 or 10054 or 10060;
}
