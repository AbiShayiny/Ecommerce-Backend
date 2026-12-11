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
public sealed class AssistantConversationsController(
    IAssistantConversationService conversations,
    ILogger<AssistantConversationsController> logger) : ControllerBase
{
    public const string CreateRateLimitPolicy = "assistant-conversation-create";

    [HttpGet("/api/assistant/conversations")]
    [ProducesResponseType<AssistantConversationListResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> List([FromQuery] AssistantConversationListQuery query, CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "private, no-store";
        foreach (var name in Request.Query.Keys)
        {
            if (!string.Equals(name, "page", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(name, "pageSize", StringComparison.OrdinalIgnoreCase))
                ModelState.AddModelError(name, "This query parameter is not supported.");
            else if (Request.Query[name].Count != 1 || string.IsNullOrWhiteSpace(Request.Query[name][0]) ||
                Request.Query[name][0]!.Contains(','))
                ModelState.AddModelError(name, "Supply exactly one non-empty integer value.");
        }
        if (query.Page < 1 || query.PageSize is < 1 or > AssistantConversationListQuery.MaximumPageSize ||
            ((long)query.Page - 1) * query.PageSize > int.MaxValue)
            ModelState.AddModelError("pagination", "Provide valid pagination values.");
        if (!ModelState.IsValid) return ValidationProblem(ModelState);

        var account = HttpContext.Features.Get<AuthenticatedJwtAccount>();
        if (account is null || !Guid.TryParseExact(
            User.FindFirst(JwtOptions.SessionClaimType)?.Value, "D", out var sessionId) || sessionId == Guid.Empty)
            return Unauthorized();

        try
        {
            var result = await conversations.ListOwnedAsync(account.UserId, account.TokenVersion, sessionId, query, cancellationToken);
            return result.Outcome switch
            {
                AssistantConversationHistoryReadOutcome.Retrieved when result.Conversations is not null => Ok(result.Conversations),
                AssistantConversationHistoryReadOutcome.InvalidRequest => ValidationProblem("Provide valid pagination values."),
                AssistantConversationHistoryReadOutcome.Unauthorized => Unauthorized(),
                AssistantConversationHistoryReadOutcome.Forbidden => Forbid(),
                _ => throw new InvalidOperationException("Unexpected conversation-list result.")
            };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception exception) when (IsRecognizedDatabaseUnavailable(exception))
        {
            logger.LogWarning("Assistant conversation listing is temporarily unavailable. Request ID {RequestId}.", HttpContext.TraceIdentifier);
            return Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: "Conversations are temporarily unavailable.");
        }
        catch (Exception)
        {
            logger.LogError("Assistant conversation listing failed. Request ID {RequestId}.", HttpContext.TraceIdentifier);
            return Problem(statusCode: StatusCodes.Status500InternalServerError, title: "Unable to retrieve conversations.");
        }
    }

    [HttpPost("/api/assistant/conversations")]
    [Consumes("application/json")]
    [EnableRateLimiting(CreateRateLimitPolicy)]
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

    [HttpGet("/api/assistant/conversations/{conversationId:guid}")]
    [ProducesResponseType<AssistantConversationHistoryResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> GetHistory(
        Guid conversationId,
        [FromQuery] AssistantConversationHistoryQuery query,
        CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "private, no-store";
        if (!ValidateHistoryQueryShape())
        {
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
            var result = await conversations.GetHistoryAsync(
                conversationId,
                account.UserId,
                account.TokenVersion,
                sessionId,
                query,
                cancellationToken);
            return result.Outcome switch
            {
                AssistantConversationHistoryReadOutcome.Retrieved when result.History is not null =>
                    Ok(result.History),
                AssistantConversationHistoryReadOutcome.InvalidRequest =>
                    Problem(statusCode: StatusCodes.Status400BadRequest, title: "Provide valid pagination values."),
                AssistantConversationHistoryReadOutcome.Unauthorized => Unauthorized(),
                AssistantConversationHistoryReadOutcome.Forbidden => Forbid(),
                AssistantConversationHistoryReadOutcome.NotFound => ConversationNotFound(),
                _ => throw new InvalidOperationException("Unexpected conversation history result.")
            };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception) when (IsRecognizedDatabaseUnavailable(exception))
        {
            logger.LogWarning("Assistant conversation history is temporarily unavailable. Request ID {RequestId}.",
                HttpContext.TraceIdentifier);
            return Problem(statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "Conversation history is temporarily unavailable.");
        }
        catch (Exception)
        {
            logger.LogError("Assistant conversation history failed. Request ID {RequestId}.",
                HttpContext.TraceIdentifier);
            return Problem(statusCode: StatusCodes.Status500InternalServerError,
                title: "Unable to retrieve conversation history.");
        }
    }

    private bool ValidateHistoryQueryShape()
    {
        var allowedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "pageSize",
            "beforeSequence"
        };

        foreach (var name in Request.Query.Keys)
        {
            if (!allowedNames.Contains(name))
            {
                ModelState.AddModelError(name, "This query parameter is not supported.");
                continue;
            }

            var values = Request.Query[name];
            if (values.Count != 1 || string.IsNullOrWhiteSpace(values[0]) || values[0]!.Contains(','))
            {
                ModelState.AddModelError(name, "Supply exactly one non-empty integer value.");
            }
        }

        return ModelState.IsValid;
    }

    private IActionResult ConversationNotFound() =>
        Problem(statusCode: StatusCodes.Status404NotFound, title: "Conversation not found.");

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
