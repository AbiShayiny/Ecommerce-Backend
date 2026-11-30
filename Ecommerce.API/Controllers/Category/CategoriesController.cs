using Ecommerce_Backend.Application.DTOs.Category;
using Ecommerce_Backend.Application.Services.Interfaces.Category;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Ecommerce_Backend.Controllers.Category;

[ApiController]
[AllowAnonymous]
[Route("api/categories")]
public sealed class CategoriesController(ICategoryService categoryService) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<CategoryResponse>>> List(CancellationToken cancellationToken) =>
        Ok(await categoryService.ListPublicAsync(cancellationToken));
}
