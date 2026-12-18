using Ecommerce_Backend.Application.DTOs.Chatbot;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Chatbot;
using Ecommerce_Backend.Domain.Constants;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Ecommerce_Backend.Controllers.Chatbot;

[ApiController]
[Authorize(Roles = UserRoles.Buyer)]
[Route("api/assistant")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class AssistantController(IAssistantConversationService assistant) : ControllerBase
{
    internal const string ChatbotRateLimitPolicy = "AssistantChatbot";

    [HttpPost("conversations")]
    public ActionResult<AssistantConversationCreated> Create()
    {
        var account = HttpContext.Features.Get<AuthenticatedJwtAccount>();
        return account is null ? Unauthorized() : Ok(assistant.Create(account.UserId));
    }

    [HttpGet("conversations/{conversationId:guid}")]
    public ActionResult<AssistantHistoryResponse> History(
        Guid conversationId, [FromQuery] int pageSize = 20, [FromQuery] long? beforeSequence = null)
    {
        if (conversationId == Guid.Empty || pageSize is < 1 or > 100 || beforeSequence is <= 0) return BadRequest();
        var account = HttpContext.Features.Get<AuthenticatedJwtAccount>();
        if (account is null) return Unauthorized();
        var history = assistant.GetHistory(account.UserId, conversationId, pageSize, beforeSequence);
        return history is null ? NotFound() : Ok(history);
    }

    [HttpPost("conversations/{conversationId:guid}/messages")]
    [EnableRateLimiting(ChatbotRateLimitPolicy)]
    public async Task<ActionResult<AssistantSendResponse>> Send(
        Guid conversationId, [FromBody] AssistantMessageRequest request,
        CancellationToken cancellationToken)
    {
        if (conversationId == Guid.Empty) return NotFound();
        var account = HttpContext.Features.Get<AuthenticatedJwtAccount>();
        if (account is null) return Unauthorized();
        var result = await assistant.SendAsync(account.UserId, conversationId, request, cancellationToken);
        return result.Status switch
        {
            AssistantSendStatus.Succeeded when result.Response is not null => Ok(result.Response),
            AssistantSendStatus.InvalidRequest => Problem(statusCode: 400,
                title: "Message must be between 1 and 2000 characters.") ,
            AssistantSendStatus.NotFound => NotFound(),
            AssistantSendStatus.MissingConfiguration => Problem(statusCode: 503,
                title: "The AI assistant is not configured. Set GEMINI_API_KEY on the backend."),
            AssistantSendStatus.RateLimited => Problem(statusCode: 429,
                title: "The AI assistant is temporarily rate limited. Try again shortly."),
            AssistantSendStatus.EmptyResponse => Problem(statusCode: 502,
                title: "The AI assistant returned no usable response."),
            AssistantSendStatus.Cancelled => Problem(statusCode: 499,
                title: "The AI request was cancelled."),
            _ => Problem(statusCode: 503, title: "The AI assistant is temporarily unavailable.")
        };
    }
}
