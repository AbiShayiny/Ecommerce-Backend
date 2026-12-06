using System.Text.Json;
using Ecommerce_Backend.Application.DTOs.Chatbot;
using Ecommerce_Backend.Application.Repositories.Interfaces.Chatbot;
using Ecommerce_Backend.Application.Services.Implementations.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Chatbot;
using Ecommerce_Backend.Configuration;
using Ecommerce_Backend.Domain.Constants;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Ecommerce_Backend.Controllers.Chatbot;

[ApiController]
[Authorize(Roles = UserRoles.Buyer)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class AssistantMessagesController(
    IAssistantMessageService messages,
    ILogger<AssistantMessagesController> logger) : ControllerBase
{
    public const string SubmitRateLimitPolicy = "assistant-message-submit";
    public const int MaximumRequestBodyBytes = 16 * 1024;

    [HttpPost("/api/assistant/conversations/{conversationId:guid}/messages")]
    [Consumes("application/json")]
    [RequestSizeLimit(MaximumRequestBodyBytes)]
    [EnableRateLimiting(SubmitRateLimitPolicy)]
    [ProducesResponseType<AssistantMessageSubmissionResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status413PayloadTooLarge)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status415UnsupportedMediaType)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status502BadGateway)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status504GatewayTimeout)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> Submit(
        Guid conversationId,
        [FromBody] JsonElement request,
        CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";
        if (conversationId == Guid.Empty || !TryReadMessage(request, out var message))
        {
            ModelState.AddModelError("message", "Provide exactly one non-empty message string of at most 2,000 characters.");
            return ValidationProblem(ModelState);
        }

        var account = HttpContext.Features.Get<AuthenticatedJwtAccount>();
        if (account is null || !Guid.TryParseExact(
            User.FindFirst(JwtOptions.SessionClaimType)?.Value, "D", out var sessionId) ||
            sessionId == Guid.Empty)
        {
            return Unauthorized();
        }

        try
        {
            var result = await messages.SubmitAsync(
                conversationId, account.UserId, account.TokenVersion, sessionId, message, cancellationToken);
            return result.Status switch
            {
                AssistantMessageSubmissionStatus.Created when result.Response is not null =>
                    StatusCode(StatusCodes.Status201Created, result.Response),
                AssistantMessageSubmissionStatus.Unauthorized => Unauthorized(),
                AssistantMessageSubmissionStatus.Forbidden => Forbid(),
                AssistantMessageSubmissionStatus.NotFound => Problem(
                    statusCode: StatusCodes.Status404NotFound, title: "Conversation not found."),
                AssistantMessageSubmissionStatus.Busy => Problem(
                    statusCode: StatusCodes.Status409Conflict,
                    title: "Another message is being processed for this conversation."),
                AssistantMessageSubmissionStatus.ProviderBusy => Problem(
                    statusCode: StatusCodes.Status503ServiceUnavailable,
                    title: "The Assistant is temporarily busy."),
                AssistantMessageSubmissionStatus.Conflict => Problem(
                    statusCode: StatusCodes.Status409Conflict,
                    title: "The conversation or catalogue changed. Submit the message again."),
                AssistantMessageSubmissionStatus.ProviderTimeout => Problem(
                    statusCode: StatusCodes.Status504GatewayTimeout,
                    title: "The Assistant is taking too long to respond."),
                AssistantMessageSubmissionStatus.InvalidProviderResponse => Problem(
                    statusCode: StatusCodes.Status502BadGateway,
                    title: "The Assistant returned an unusable response."),
                AssistantMessageSubmissionStatus.ProviderUnavailable or
                    AssistantMessageSubmissionStatus.DatabaseUnavailable or
                    AssistantMessageSubmissionStatus.PersistenceOutcomeUnknown => Problem(
                    statusCode: StatusCodes.Status503ServiceUnavailable,
                    title: "The Assistant is temporarily unavailable."),
                AssistantMessageSubmissionStatus.InvalidRequest => Problem(
                    statusCode: StatusCodes.Status400BadRequest,
                    title: "Provide a valid message."),
                _ => Problem(statusCode: StatusCodes.Status500InternalServerError,
                    title: "Unable to submit the conversation message.")
            };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (AssistantMessagePersistenceOutcomeUnknownException)
        {
            logger.LogWarning("Assistant message persistence outcome could not be confirmed. Request ID {RequestId}.",
                HttpContext.TraceIdentifier);
            return Problem(statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "The Assistant is temporarily unavailable.");
        }
        catch (Exception exception) when (IsRecognizedDatabaseUnavailable(exception))
        {
            logger.LogWarning("Assistant message persistence is temporarily unavailable. Request ID {RequestId}.",
                HttpContext.TraceIdentifier);
            return Problem(statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "The Assistant is temporarily unavailable.");
        }
        catch (Exception)
        {
            logger.LogError("Assistant message submission failed. Request ID {RequestId}.",
                HttpContext.TraceIdentifier);
            return Problem(statusCode: StatusCodes.Status500InternalServerError,
                title: "Unable to submit the conversation message.");
        }
    }

    private static bool TryReadMessage(JsonElement request, out string message)
    {
        message = string.Empty;
        if (request.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        var properties = request.EnumerateObject().ToArray();
        if (properties.Length != 1 || properties[0].Name != "message" ||
            properties[0].Value.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        var value = properties[0].Value.GetString();
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        message = value.Trim();
        return message.Length <= IAssistantMessageService.MaximumBuyerMessageLength &&
            message.All(character => !char.IsControl(character) || character is '\r' or '\n' or '\t');
    }

    private static bool IsRecognizedDatabaseUnavailable(Exception exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (SqlServerAvailability.IsUnavailable(current))
            {
                return true;
            }
        }

        return false;
    }
}
