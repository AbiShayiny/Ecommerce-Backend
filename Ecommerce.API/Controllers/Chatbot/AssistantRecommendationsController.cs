using Ecommerce_Backend.Application.Services.Interfaces.Chatbot;
using Ecommerce_Backend.Application.Services.Implementations.Chatbot;
using Ecommerce_Backend.Configuration;
using Ecommerce_Backend.Domain.Constants;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Ecommerce_Backend.Controllers.Chatbot;

[ApiController]
[Authorize(Roles = UserRoles.Buyer)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class AssistantRecommendationsController(
    IAssistantRecommendationService recommendations) : ControllerBase
{
    [HttpPost("/api/assistant/recommendations")]
    [Consumes("application/json")]
    [RequestSizeLimit(16 * 1024)]
    [EnableRateLimiting(AssistantMessagesController.SubmitRateLimitPolicy)]
    public async Task<IActionResult> Recommend(
        RecommendationRequest request,
        CancellationToken cancellationToken)
    {
        var message = request.Message?.Trim();
        if (string.IsNullOrWhiteSpace(message) || message.Length > AssistantRecommendationService.MaximumBuyerMessageLength)
        {
            return Problem(statusCode: StatusCodes.Status400BadRequest, title: "Provide a valid recommendation request.");
        }

        var result = await recommendations.RecommendAsync(message, cancellationToken);
        return result.Status switch
        {
            AssistantRecommendationStatus.Created => Ok(new RecommendationResponse(result.Content!, result.Recommendations!)),
            AssistantRecommendationStatus.ProviderBusy => Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: "The Assistant is temporarily busy."),
            AssistantRecommendationStatus.ProviderUnavailable => Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: "The Assistant provider is unavailable."),
            AssistantRecommendationStatus.ProviderTimeout => Problem(statusCode: StatusCodes.Status504GatewayTimeout, title: "The Assistant is taking too long to respond."),
            AssistantRecommendationStatus.InvalidProviderResponse => Problem(statusCode: StatusCodes.Status502BadGateway, title: "The Assistant returned an unusable response."),
            AssistantRecommendationStatus.Conflict => Problem(statusCode: StatusCodes.Status409Conflict, title: "The catalogue changed. Submit the request again."),
            _ => Problem(statusCode: StatusCodes.Status400BadRequest, title: "Provide a valid recommendation request.")
        };
    }

    public sealed record RecommendationRequest(string? Message);
    public sealed record RecommendationResponse(string Content, IReadOnlyList<Ecommerce_Backend.Application.DTOs.Chatbot.AssistantProductRecommendationResponse> Recommendations);
}
