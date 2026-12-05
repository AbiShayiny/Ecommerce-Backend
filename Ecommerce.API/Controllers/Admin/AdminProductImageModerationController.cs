using System.Text.Json;
using Ecommerce_Backend.Application.Validators.Admin;
using Ecommerce_Backend.Application.DTOs.Admin;
using Ecommerce_Backend.Application.Services.Interfaces.Admin;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Configuration;
using Ecommerce_Backend.Domain.Constants;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using FluentValidation;

namespace Ecommerce_Backend.Controllers.Admin;

[ApiController]
[Authorize(Roles = UserRoles.Admin)]
[Route("api/admin/products")]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
[ProducesResponseType(StatusCodes.Status403Forbidden)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class AdminProductImageModerationController(
    IAdminProductImageModerationService moderation,
    IValidator<AdminProductImageModerationRequest> validator,
    ILogger<AdminProductImageModerationController> logger) : ControllerBase
{
    private static readonly JsonSerializerOptions RequestJsonOptions = new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow
    };

    [HttpPut("{productId:int}/images/{imageId:int}/moderation-status")]
    [RequestSizeLimit(8192)]
    [ProducesResponseType<AdminProductImageModerationResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status500InternalServerError)]
    public async Task<ActionResult<AdminProductImageModerationResponse>> Moderate(
        int productId,
        int imageId,
        CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";
        if (!Request.HasJsonContentType())
        {
            return BadRequest(new ProblemDetails
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "A JSON moderation request is required."
            });
        }

        AdminProductImageModerationRequest? request;
        try
        {
            request = await JsonSerializer.DeserializeAsync<AdminProductImageModerationRequest>(
                Request.Body, RequestJsonOptions, cancellationToken);
        }
        catch (JsonException)
        {
            return BadRequest(new ProblemDetails
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "The moderation request is invalid."
            });
        }

        if (request is null)
        {
            return BadRequest(new ProblemDetails
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "A moderation request is required."
            });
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

        var admin = HttpContext.Features.Get<AuthenticatedJwtAccount>();
        var sessionClaims = User.Identities
            .SelectMany(identity => identity.FindAll(JwtOptions.SessionClaimType))
            .Take(2)
            .ToArray();
        if (admin is null || sessionClaims.Length != 1 ||
            !Guid.TryParse(sessionClaims[0].Value, out var sessionId))
        {
            return Challenge();
        }

        try
        {
            var result = await moderation.ModerateAsync(
                productId, imageId, User, admin, sessionId, request, cancellationToken);
            return result.Status switch
            {
                AdminProductImageModerationStatus.Moderated when result.Response is not null => Ok(result.Response),
                AdminProductImageModerationStatus.InvalidRequest => BadRequest(),
                AdminProductImageModerationStatus.Unauthorized => Challenge(),
                AdminProductImageModerationStatus.Forbidden => Forbid(),
                AdminProductImageModerationStatus.NotFound => Problem(
                    statusCode: StatusCodes.Status404NotFound, title: "Product image not found."),
                AdminProductImageModerationStatus.Conflict => Problem(
                    statusCode: StatusCodes.Status409Conflict,
                    title: "The Product Image moderation request conflicts with the current state."),
                AdminProductImageModerationStatus.DatabaseUnavailable or
                AdminProductImageModerationStatus.StorageUnavailable or
                AdminProductImageModerationStatus.OutcomeUnknown => Problem(
                    statusCode: StatusCodes.Status503ServiceUnavailable,
                    title: "Product Image moderation is temporarily unavailable."),
                AdminProductImageModerationStatus.Failed => Problem(
                    statusCode: StatusCodes.Status500InternalServerError,
                    title: "Product Image moderation could not be completed."),
                _ => Problem(
                    statusCode: StatusCodes.Status500InternalServerError,
                    title: "Product Image moderation could not be completed.")
            };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception failure)
        {
            logger.LogError(
                "Admin Product Image moderation failed. Failure type {FailureType}.", failure.GetType().Name);
            return Problem(
                statusCode: StatusCodes.Status500InternalServerError,
                title: "Product Image moderation could not be completed.");
        }
    }
}
