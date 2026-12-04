using Ecommerce_Backend.Application.DTOs.Category;
using Ecommerce_Backend.Application.Services.Interfaces.Category;
using Ecommerce_Backend.Domain.Constants;
using FluentValidation;
using FluentValidation.Results;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Ecommerce_Backend.Controllers.Category;

[ApiController]
[Authorize(Roles = UserRoles.Admin)]
[Route("api/admin/categories")]
public sealed class AdminCategoriesController(
    ICategoryService categoryService,
    IValidator<CreateCategoryRequest> createValidator,
    IValidator<UpdateCategoryRequest> updateValidator) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<CategoryResponse>>> List(CancellationToken cancellationToken) =>
        Ok(await categoryService.ListAdminAsync(cancellationToken));

    [HttpGet("{id:int}")]
    public async Task<ActionResult<CategoryResponse>> Get(int id, CancellationToken cancellationToken)
    {
        var categories = await categoryService.ListAdminAsync(cancellationToken);
        var category = categories.FirstOrDefault(item => item.Id == id);
        return category is null ? NotFound() : Ok(category);
    }

    [HttpPost]
    public async Task<ActionResult<CategoryResponse>> Create(
        CreateCategoryRequest request, CancellationToken cancellationToken)
    {
        var validation = await createValidator.ValidateAsync(request, cancellationToken);
        if (!validation.IsValid)
        {
            return InvalidRequest(validation);
        }

        var result = await categoryService.CreateAsync(request, cancellationToken);
        return result.Category is { } category
            ? CreatedAtAction(nameof(Get), new { id = category.Id }, category)
            : WriteError(result);
    }

    [HttpPut("{id:int}")]
    public async Task<ActionResult<CategoryResponse>> Update(
        int id, UpdateCategoryRequest request, CancellationToken cancellationToken)
    {
        var validation = await updateValidator.ValidateAsync(request, cancellationToken);
        if (!validation.IsValid)
        {
            return InvalidRequest(validation);
        }

        var result = await categoryService.UpdateAsync(id, request, cancellationToken);
        return result.Category is { } category ? Ok(category) : WriteError(result);
    }

    [HttpPatch("{id:int}/deactivate")]
    public async Task<ActionResult<CategoryResponse>> Deactivate(
        int id, CancellationToken cancellationToken)
    {
        var result = await categoryService.DeactivateAsync(id, cancellationToken);
        return result.Category is { } category ? Ok(category) : WriteError(result);
    }

    [HttpPatch("{id:int}/reactivate")]
    public async Task<ActionResult<CategoryResponse>> Reactivate(
        int id, CancellationToken cancellationToken)
    {
        var result = await categoryService.ReactivateAsync(id, cancellationToken);
        return result.Category is { } category ? Ok(category) : WriteError(result);
    }

    private ActionResult InvalidRequest(ValidationResult validation)
    {
        foreach (var failure in validation.Errors)
        {
            ModelState.AddModelError(failure.PropertyName, failure.ErrorMessage);
        }

        return ValidationProblem(ModelState);
    }

    private ObjectResult WriteError(CategoryWriteResult result) =>
        Problem(title: result.Error, statusCode: result.Status switch
        {
            CategoryWriteStatus.Invalid => StatusCodes.Status400BadRequest,
            CategoryWriteStatus.NotFound => StatusCodes.Status404NotFound,
            CategoryWriteStatus.Conflict => StatusCodes.Status409Conflict,
            CategoryWriteStatus.RootUnavailable => StatusCodes.Status503ServiceUnavailable,
            _ => StatusCodes.Status500InternalServerError
        });
}
