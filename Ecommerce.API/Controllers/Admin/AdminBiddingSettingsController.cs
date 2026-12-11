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

    [HttpGet("v2")]
    [ProducesResponseType<AdminBiddingSettingsResponseV2>(StatusCodes.Status200OK)]
    public async Task<ActionResult<AdminBiddingSettingsResponseV2>> GetV2(CancellationToken cancellationToken) =>
        Ok(AdminBiddingSettingsResponseV2.From(await service.GetAdminSettingsAsync(cancellationToken)));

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

    [HttpPut("v2")]
    [Consumes("application/json")]
    [ProducesResponseType<AdminBiddingSettingsResponseV2>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<AdminBiddingSettingsResponseV2>> PutV2(
        [FromBody] UpdateBiddingSettingsRequestV2 request, CancellationToken cancellationToken)
    {
        if (!request.TryToLegacy(out var legacy))
        {
            ModelState.AddModelError(nameof(request.ExpectedCurrentVersionId), "Supply a positive Int64 decimal string.");
            return ValidationProblem(ModelState);
        }
        var account = HttpContext.Features.Get<AuthenticatedJwtAccount>();
        if (account is null || account.UserId == Guid.Empty) return Challenge();
        var validation = await validator.ValidateAsync(legacy, cancellationToken);
        if (!validation.IsValid)
        {
            foreach (var error in validation.Errors) ModelState.AddModelError(error.PropertyName, error.ErrorMessage);
            return ValidationProblem(ModelState);
        }
        var updated = await service.UpdateAsync(account.UserId, legacy, cancellationToken);
        return updated is null
            ? Problem(statusCode: StatusCodes.Status409Conflict, title: "Bidding settings have changed. Retrieve the current version and retry.")
            : Ok(AdminBiddingSettingsResponseV2.From(updated));
    }
}
