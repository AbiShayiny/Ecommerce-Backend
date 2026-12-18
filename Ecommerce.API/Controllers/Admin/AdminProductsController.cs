using Ecommerce_Backend.Application.DTOs.Admin;
using Ecommerce_Backend.Application.Services.Implementations.Admin;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Application.Repositories.Interfaces.Product;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Domain.Enums.Product;
using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Ecommerce_Backend.Controllers.Admin;

[ApiController]
[Authorize(Roles = UserRoles.Admin)]
[Route("api/admin/products")]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
[ProducesResponseType(StatusCodes.Status403Forbidden)]
public sealed class AdminProductsController(
    AdminProductModerationService moderationService,
    IValidator<ProductModerationRequest> validator,
    IProductRepository products) : ControllerBase
{
    [HttpGet]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<ActionResult<AdminProductDiscoveryPage>> List([FromQuery] AdminProductDiscoveryQuery query, CancellationToken cancellationToken)
    {
        if (query.Page < 1 || query.PageSize is < 1 or > 100 || query.CategoryId is <= 0 || query.SupplierId is <= 0 ||
            query.Search?.Length > 100 || !ValidFilter<ProductStatus>(query.ProductStatus) ||
            !ValidFilter<ProductModerationStatus>(query.ModerationStatus))
            return Problem(statusCode: StatusCodes.Status400BadRequest, title: "Invalid product discovery filters.");
        return Ok(await products.ListForAdminAsync(query, cancellationToken));
    }

    private static bool ValidFilter<T>(string? value) where T : struct, Enum =>
        string.IsNullOrEmpty(value) || Enum.GetNames<T>().Any(name => string.Equals(name, value, StringComparison.OrdinalIgnoreCase));

    [HttpPut("{productId:int}/moderation-status")]
    [ProducesResponseType<ProductModerationResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ProductModerationResponse>> SetModerationStatus(
        int productId, [FromBody] ProductModerationRequest request, CancellationToken cancellationToken)
    {
        var actor = HttpContext.Features.Get<AuthenticatedJwtAccount>();
        if (actor is null)
        {
            return Challenge();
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

        var decision = Enum.Parse<ProductModerationStatus>(request.ModerationStatus!, ignoreCase: true);
        var status = await moderationService.DecideAsync(
            productId, actor.UserId, decision, request.Reason, cancellationToken);
        if (status is null)
        {
            return NotFound();
        }

        if (status != decision)
        {
            return Problem(
                title: "The product cannot transition to the requested moderation status.",
                statusCode: StatusCodes.Status409Conflict);
        }

        return Ok(new ProductModerationResponse(productId, status.Value.ToString()));
    }
}
