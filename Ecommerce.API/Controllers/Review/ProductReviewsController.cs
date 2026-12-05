using Ecommerce_Backend.Application.DTOs.Review;
using Ecommerce_Backend.Application.Services.Interfaces.Review;
using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;

namespace Ecommerce_Backend.Controllers.Review;

[ApiController]
[AllowAnonymous]
[Route("api/products/{productId:int}/reviews")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class ProductReviewsController(
    IProductReviewService reviews,
    IValidator<ProductReviewsQuery> validator,
    ILogger<ProductReviewsController> logger) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<ProductReviewsResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status500InternalServerError)]
    public async Task<ActionResult<ProductReviewsResponse>> Get(
        int productId, [FromQuery] ProductReviewsQuery query, CancellationToken cancellationToken)
    {
        if (productId <= 0)
        {
            ModelState.AddModelError(nameof(productId), "Product ID must be positive.");
        }

        foreach (var field in new[] { "page", "pageSize" })
        {
            if (Request.Query.TryGetValue(field, out var values) &&
                (values.Count != 1 || string.IsNullOrWhiteSpace(values[0])))
            {
                ModelState.AddModelError(field, "Supply one non-empty value.");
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
            var response = await reviews.GetPublicReviewsAsync(productId, query, cancellationToken);
            return response is null ? Problem(statusCode: 404, title: "Product not found.") : Ok(response);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (SqlException exception) when (exception.Number is -2 or 53 or 64 or 233 or 1205 or 1222 or 10053 or 10054 or 10060)
        {
            logger.LogWarning(exception, "Temporary persistence failure while reading product reviews.");
            return Problem(statusCode: 503, title: "Product reviews are temporarily unavailable.");
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Failed to read product reviews.");
            return Problem(statusCode: 500, title: "Product reviews could not be retrieved.");
        }
    }
}
