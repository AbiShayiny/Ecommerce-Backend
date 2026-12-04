using Ecommerce_Backend.Application.DTOs.Category;
using Ecommerce_Backend.Application.Exceptions.Category;
using Ecommerce_Backend.Application.Services.Interfaces.Category;
using Ecommerce_Backend.Application.Validators.Category;
using Ecommerce_Backend.Domain.Constants;
using FluentValidation.Results;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using CategoryEntity = Ecommerce_Backend.Domain.Entities.Category.Category;

namespace Ecommerce_Backend.Controllers.Category;

[ApiController]
[Route("api/admin/categories")]
[Authorize(Roles = UserRoles.Admin)]
public sealed class CategoriesController(
    ICategoryService categoryService,
    CreateCategoryRequestValidator createValidator,
    UpdateCategoryRequestValidator updateValidator) : ControllerBase
{
    [HttpPost]
    public async Task<ActionResult<CategoryResponse>> Create(
        [FromBody] CreateCategoryRequest request, CancellationToken cancellationToken)
    {
        var validation = await createValidator.ValidateAsync(request, cancellationToken);
        if (!validation.IsValid)
        {
            return ValidationFailure(validation);
        }

        return await ExecuteMutationAsync(async () => request.ParentCategoryId is int parentId
            ? await categoryService.CreateSubcategoryAsync(parentId, request.Name, request.Description, cancellationToken)
            : await categoryService.CreateParentAsync(request.Name, request.Description, cancellationToken),
            created: true);
    }

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<CategoryResponse>>> List(CancellationToken cancellationToken)
    {
        var categories = await categoryService.ListAsync(cancellationToken);
        return Ok(categories.Select(Map).ToArray());
    }

    [HttpGet("{id:int}")]
    public async Task<ActionResult<CategoryResponse>> GetById(int id, CancellationToken cancellationToken)
    {
        var category = await categoryService.GetByIdAsync(id, cancellationToken);
        return category is null
            ? Problem(title: "Category not found.", statusCode: StatusCodes.Status404NotFound)
            : Ok(Map(category));
    }

    [HttpPut("{id:int}")]
    public async Task<ActionResult<CategoryResponse>> Update(
        int id, [FromBody] UpdateCategoryRequest request, CancellationToken cancellationToken)
    {
        var validation = await updateValidator.ValidateAsync(request, cancellationToken);
        if (!validation.IsValid)
        {
            return ValidationFailure(validation);
        }

        return await ExecuteMutationAsync(() =>
            categoryService.UpdateAsync(id, request.Name, request.Description, cancellationToken));
    }

    [HttpPatch("{id:int}/deactivate")]
    public Task<ActionResult<CategoryResponse>> Deactivate(int id, CancellationToken cancellationToken)
    {
        return ExecuteMutationAsync(() => categoryService.DeactivateAsync(id, cancellationToken));
    }

    [HttpPatch("{id:int}/reactivate")]
    public Task<ActionResult<CategoryResponse>> Reactivate(int id, CancellationToken cancellationToken)
    {
        return ExecuteMutationAsync(() => categoryService.ReactivateAsync(id, cancellationToken));
    }

    private async Task<ActionResult<CategoryResponse>> ExecuteMutationAsync(
        Func<Task<CategoryEntity?>> operation, bool created = false)
    {
        try
        {
            var category = await operation();
            if (category is null)
            {
                return Problem(title: "Category or Parent Category not found.",
                    statusCode: StatusCodes.Status404NotFound);
            }

            var response = Map(category);
            return created
                ? CreatedAtAction(nameof(GetById), new { id = category.Id }, response)
                : Ok(response);
        }
        catch (DuplicateCategoryNameException)
        {
            return Problem(title: "A Category with this name already exists.",
                statusCode: StatusCodes.Status409Conflict);
        }
        catch (InvalidCategoryParentException)
        {
            return Problem(title: "A Subcategory cannot be used as a Parent Category.",
                statusCode: StatusCodes.Status400BadRequest);
        }
        catch (ArgumentException exception) when (
            exception.GetType() == typeof(ArgumentException) && exception.ParamName == "name")
        {
            ModelState.AddModelError(nameof(CreateCategoryRequest.Name),
                "Category Name is required and must not exceed 200 characters.");
            return ValidationProblem(ModelState);
        }
    }

    private ActionResult ValidationFailure(ValidationResult validation)
    {
        foreach (var error in validation.Errors)
        {
            ModelState.AddModelError(error.PropertyName, error.ErrorMessage);
        }

        return ValidationProblem(ModelState);
    }

    private static CategoryResponse Map(CategoryEntity category)
    {
        return new CategoryResponse
        {
            Id = category.Id,
            Name = category.Name,
            Description = category.Description,
            ParentCategoryId = category.ParentCategoryId,
            IsActive = category.IsActive
        };
    }
}
