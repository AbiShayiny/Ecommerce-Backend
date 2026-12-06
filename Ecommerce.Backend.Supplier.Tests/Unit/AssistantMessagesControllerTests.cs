using System.Security.Claims;
using System.Text.Json;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Chatbot;
using Ecommerce_Backend.Configuration;
using Ecommerce_Backend.Controllers.Chatbot;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Ecommerce.Backend.Supplier.Tests.Unit;

public sealed class AssistantMessagesControllerTests
{
    [Fact]
    public async Task UnavailableFailClosedProviderResultMapsToSanitizedHttp503()
    {
        var userId = Guid.NewGuid();
        var sessionId = Guid.NewGuid();
        var service = new UnavailableAssistantMessageService();
        var context = new DefaultHttpContext();
        context.Features.Set(new AuthenticatedJwtAccount(userId, 1));
        context.User = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(JwtOptions.SessionClaimType, sessionId.ToString("D"))], "test"));
        var controller = new AssistantMessagesController(service, NullLogger<AssistantMessagesController>.Instance)
        {
            ControllerContext = new ControllerContext { HttpContext = context }
        };
        using var body = JsonDocument.Parse("""{"message":"help me shop"}""");

        var action = await controller.Submit(Guid.NewGuid(), body.RootElement, CancellationToken.None);

        var result = Assert.IsType<ObjectResult>(action);
        Assert.Equal(StatusCodes.Status503ServiceUnavailable, result.StatusCode);
        var problem = Assert.IsType<ProblemDetails>(result.Value);
        Assert.Equal("The Assistant is temporarily unavailable.", problem.Title);
        Assert.Equal(1, service.CallCount);
        Assert.Equal(userId, service.BuyerUserId);
        Assert.Equal(sessionId, service.SessionId);
    }

    private sealed class UnavailableAssistantMessageService : IAssistantMessageService
    {
        public int CallCount { get; private set; }
        public Guid BuyerUserId { get; private set; }
        public Guid SessionId { get; private set; }

        public Task<AssistantMessageSubmissionResult> SubmitAsync(
            Guid conversationId,
            Guid buyerUserId,
            long tokenVersion,
            Guid sessionId,
            string normalizedBuyerMessage,
            CancellationToken cancellationToken)
        {
            CallCount++;
            BuyerUserId = buyerUserId;
            SessionId = sessionId;
            return Task.FromResult(new AssistantMessageSubmissionResult(
                AssistantMessageSubmissionStatus.ProviderUnavailable));
        }
    }
}
