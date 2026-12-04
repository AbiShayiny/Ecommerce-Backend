using Ecommerce_Backend.Application.DTOs.Supplier;
using Ecommerce_Backend.Application.Services.Interfaces.Supplier;
using Ecommerce_Backend.Domain.Constants;
using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Ecommerce_Backend.Controllers.Supplier;

[ApiController]
[Route("api/supplier/categories")]
[Authorize(Roles = UserRoles.Supplier)]
public sealed class SupplierCategoriesController(
    ISupplierCategoryService supplierCategoryService,
    IValidator<ReplaceSupplierCategoriesRequest> validator) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<SupplierCategoryResponse>> Get(CancellationToken cancellationToken)
    {
        var categoryIds = await supplierCategoryService.GetSelectedCategoryIdsAsync(User, cancellationToken);
        if (categoryIds is null)
        {
            return Forbid();
        }

        return Ok(new SupplierCategoryResponse { CategoryIds = categoryIds });
    }

    [HttpPut]
    public async Task<IActionResult> Replace(
        [FromBody] ReplaceSupplierCategoriesRequest request, CancellationToken cancellationToken)
    {
        var validation = await validator.ValidateAsync(request, cancellationToken);
        if (!validation.IsValid)
        {
            foreach (var error in validation.Errors)
            {
                ModelState.AddModelError(error.PropertyName, error.ErrorMessage);
            }

            return ValidationProblem(ModelState);
        }

        var result = await supplierCategoryService.ReplaceSelectedCategoryIdsAsync(
            User, request.CategoryIds, cancellationToken);

        return result.Outcome switch
        {
            SupplierCategoryReplacementOutcome.Succeeded => Ok(),
            SupplierCategoryReplacementOutcome.AccessDenied => Forbid(),
            SupplierCategoryReplacementOutcome.InvalidCategorySelection => Problem(
                title: "One or more selected Categories are invalid or ineligible.",
                statusCode: StatusCodes.Status400BadRequest),
            _ => throw new InvalidOperationException("Unsupported Supplier Category replacement outcome.")
        };
    }
}
