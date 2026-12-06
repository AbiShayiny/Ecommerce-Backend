using System.Text.Json;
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
[EnableRateLimiting(CreateRateLimitPolicy)]
public sealed class AssistantConversationsController(
    IAssistantConversationService conversations,
    ILogger<AssistantConversationsController> logger) : ControllerBase
{
    public const string CreateRateLimitPolicy = "assistant-conversation-create";

    [HttpPost("/api/assistant/conversations")]
    [Consumes("application/json")]
    [ProducesResponseType(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status415UnsupportedMediaType)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> Create([FromBody] JsonElement request, CancellationToken cancellationToken)
    {
        if (request.ValueKind != JsonValueKind.Object || request.EnumerateObject().Any())
        {
            ModelState.AddModelError("body", "Only an empty JSON object is accepted.");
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
            var result = await conversations.CreateAsync(
                account.UserId, account.TokenVersion, sessionId, cancellationToken);
            return result.Outcome switch
            {
                AssistantConversationServiceOutcome.Created when result.Conversation is not null =>
                    StatusCode(StatusCodes.Status201Created, result.Conversation),
                AssistantConversationServiceOutcome.Unauthorized => Unauthorized(),
                AssistantConversationServiceOutcome.Forbidden => Forbid(),
                _ => throw new InvalidOperationException("Unexpected assistant conversation creation result.")
            };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (AssistantConversationPersistenceOutcomeUnknownException)
        {
            logger.LogWarning("Assistant conversation creation outcome could not be confirmed.");
            return Problem(statusCode: 503, title: "Conversation creation is temporarily unavailable.");
        }
        catch (Exception exception) when (IsRecognizedDatabaseUnavailable(exception))
        {
            logger.LogWarning("Assistant conversation creation is temporarily unavailable.");
            return Problem(statusCode: 503, title: "Conversation creation is temporarily unavailable.");
        }
        catch (Exception)
        {
            logger.LogError("Assistant conversation creation failed. Request ID {RequestId}.",
                HttpContext.TraceIdentifier);
            return Problem(statusCode: 500, title: "Unable to create the conversation.");
        }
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
