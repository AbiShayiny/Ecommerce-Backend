using Ecommerce_Backend.Application.DTOs.Admin;
using Ecommerce_Backend.Application.Services.Implementations.Admin;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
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
    IValidator<ProductModerationRequest> validator) : ControllerBase
{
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
