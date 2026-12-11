using System.Data.Common;
using Ecommerce_Backend.Application.DTOs.Admin;
using Ecommerce_Backend.Application.Services.Implementations.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Admin;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Domain.Constants;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Ecommerce_Backend.Controllers.Admin;

[ApiController]
[Authorize(Roles = UserRoles.Admin)]
[Route("api/admin/products/images")]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
[ProducesResponseType(StatusCodes.Status403Forbidden)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class AdminPendingProductImagesController(
    IAdminPendingProductImagesService pendingImagesService,
    ILogger<AdminPendingProductImagesController> logger) : ControllerBase
{
    [HttpGet("pending")]
    [ProducesResponseType<AdminPendingProductImagesResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status500InternalServerError)]
    public async Task<ActionResult<AdminPendingProductImagesResponse>> List(
        [FromQuery] AdminPendingProductImagesQuery query,
        CancellationToken cancellationToken)
    {
        var admin = HttpContext.Features.Get<AuthenticatedJwtAccount>();
        if (admin is null)
        {
            return Challenge();
        }

        try
        {
            var response = await pendingImagesService.ListAsync(admin, query, cancellationToken);
            return response is null ? Challenge() : Ok(response);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception) when (IsTemporaryDatabaseFailure(exception))
        {
            logger.LogWarning(exception, "The Admin pending Product Image listing is temporarily unavailable.");
            return Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "The pending Product Image listing is temporarily unavailable.");
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "The Admin pending Product Image listing failed unexpectedly.");
            return Problem(
                statusCode: StatusCodes.Status500InternalServerError,
                title: "The pending Product Image listing failed.");
        }
    }

    private static bool IsTemporaryDatabaseFailure(Exception exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (SqlServerAvailability.IsUnavailable(current) ||
                current is DbException { InnerException: SqlException sqlException } &&
                SqlServerAvailability.IsUnavailable(sqlException))
            {
                return true;
            }
        }

        return false;
    }
}
