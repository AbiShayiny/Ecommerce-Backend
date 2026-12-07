using Ecommerce_Backend.Application.DTOs.Bidding;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Bidding;
using Ecommerce_Backend.Domain.Constants;
using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Ecommerce_Backend.Controllers.Admin;

[ApiController]
[Authorize(Roles = UserRoles.Admin)]
[Route("api/admin/bidding/settings")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class AdminBiddingSettingsController(
    IBiddingSettingsService service, IValidator<UpdateBiddingSettingsRequest> validator) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<AdminBiddingSettingsResponse>> Get(CancellationToken cancellationToken) =>
        Ok(await service.GetAdminSettingsAsync(cancellationToken));

    [HttpPut]
    [Consumes("application/json")]
    [ProducesResponseType<AdminBiddingSettingsResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<AdminBiddingSettingsResponse>> Put(
        [FromBody] UpdateBiddingSettingsRequest request, CancellationToken cancellationToken)
    {
        var account = HttpContext.Features.Get<AuthenticatedJwtAccount>();
        if (account is null || account.UserId == Guid.Empty)
        {
            return Challenge();
        }

        var validation = await validator.ValidateAsync(request, cancellationToken);
        if (!validation.IsValid)
        {
            foreach (var error in validation.Errors)
            {
                ModelState.AddModelError(error.PropertyName, error.ErrorMessage);
            }

            return ValidationProblem(ModelState);
        }

        var updated = await service.UpdateAsync(account.UserId, request, cancellationToken);
        if (updated is null)
        {
            return Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "Bidding settings have changed. Retrieve the current version and retry.");
        }

        return Ok(updated);
    }
}
