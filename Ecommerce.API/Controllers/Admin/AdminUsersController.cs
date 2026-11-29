using Ecommerce_Backend.Application.DTOs.Admin;
using Ecommerce_Backend.Application.Services.Interfaces.Admin;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Domain.Constants;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Ecommerce_Backend.Controllers.Admin;

[ApiController]
[Authorize(Roles = UserRoles.Admin)]
[Route("api/admin/users")]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
[ProducesResponseType(StatusCodes.Status403Forbidden)]
public sealed class AdminUsersController(
    IAdminUserReadService userReadService,
    IAdminAccountStatusService accountStatusService) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<AdminUserListResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<AdminUserListResponse>> List(
        [FromQuery] AdminUserListQuery query, CancellationToken cancellationToken)
    {
        return Ok(await userReadService.ListAsync(query, cancellationToken));
    }

    [HttpGet("{userId:guid}")]
    [ProducesResponseType<AdminUserResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<AdminUserResponse>> GetById(
        Guid userId, CancellationToken cancellationToken)
    {
        var user = await userReadService.GetByIdAsync(userId, cancellationToken);

        if (user is null)
        {
            return NotFound();
        }

        return Ok(user);
    }

    [HttpPut("{userId:guid}/account-status")]
    [ProducesResponseType<AdminAccountStatusResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<AdminAccountStatusResponse>> SetAccountStatus(
        Guid userId, [FromBody] AdminAccountStatusRequest request, CancellationToken cancellationToken)
    {
        var actor = HttpContext.Features.Get<AuthenticatedJwtAccount>();

        if (actor is null)
        {
            return Challenge();
        }

        var isActive = request.IsActive!.Value;
        var result = await accountStatusService.SetStatusAsync(
            actor.UserId, actor.TokenVersion, userId, isActive, request.Reason, cancellationToken);

        return result switch
        {
            AdminAccountStatusResult.Succeeded => Ok(new AdminAccountStatusResponse(userId, isActive)),
            AdminAccountStatusResult.UnauthorizedActor => Challenge(),
            AdminAccountStatusResult.ForbiddenActor => Forbid(),
            AdminAccountStatusResult.TargetNotFound => NotFound(),
            AdminAccountStatusResult.Conflict => Problem(
                title: "The account changed during the request.",
                statusCode: StatusCodes.Status409Conflict),
            AdminAccountStatusResult.DatabaseUnavailable => Problem(
                title: "Account status updates are temporarily unavailable.",
                statusCode: StatusCodes.Status503ServiceUnavailable),
            _ => throw new InvalidOperationException("Unexpected account status update result.")
        };
    }
}
