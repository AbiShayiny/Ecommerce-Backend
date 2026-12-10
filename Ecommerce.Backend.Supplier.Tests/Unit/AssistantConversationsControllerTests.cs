using System.Security.Claims;
using Ecommerce_Backend.Application.DTOs.Chatbot;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Chatbot;
using Ecommerce_Backend.Configuration;
using Ecommerce_Backend.Controllers.Chatbot;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Ecommerce.Backend.Supplier.Tests.Unit;

public sealed class AssistantConversationsControllerTests
{
    [Fact]
    public async Task RecognizedDatabaseFailureIsSanitizedAsNoStore503()
    {
        var controller = CreateController(new FailingConversationService(new TimeoutException("private SQL details")));

        var result = await controller.GetHistory(
            Guid.NewGuid(), new AssistantConversationHistoryQuery(), CancellationToken.None);

        var problem = Assert.IsType<ObjectResult>(result);
        Assert.Equal(StatusCodes.Status503ServiceUnavailable, problem.StatusCode);
        Assert.DoesNotContain("private SQL details", System.Text.Json.JsonSerializer.Serialize(problem.Value));
        Assert.Contains("no-store", controller.Response.Headers.CacheControl.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task UnexpectedFailureIsSanitizedAsNoStore500()
    {
        var controller = CreateController(new FailingConversationService(
            new InvalidOperationException("private implementation detail")));

        var result = await controller.GetHistory(
            Guid.NewGuid(), new AssistantConversationHistoryQuery(), CancellationToken.None);

        var problem = Assert.IsType<ObjectResult>(result);
        Assert.Equal(StatusCodes.Status500InternalServerError, problem.StatusCode);
        Assert.DoesNotContain("private implementation detail", System.Text.Json.JsonSerializer.Serialize(problem.Value));
        Assert.Contains("no-store", controller.Response.Headers.CacheControl.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    private static AssistantConversationsController CreateController(IAssistantConversationService service)
    {
        var context = new DefaultHttpContext();
        context.Features.Set(new AuthenticatedJwtAccount(Guid.NewGuid(), 1));
        context.User = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(JwtOptions.SessionClaimType, Guid.NewGuid().ToString("D"))], "test"));
        return new AssistantConversationsController(service, NullLogger<AssistantConversationsController>.Instance)
        {
            ControllerContext = new ControllerContext { HttpContext = context }
        };
    }

    private sealed class FailingConversationService(Exception failure) : IAssistantConversationService
    {
        public Task<AssistantConversationListResult> ListOwnedAsync(
            Guid buyerUserId, long tokenVersion, Guid sessionId,
            AssistantConversationListQuery query, CancellationToken cancellationToken) =>
            Task.FromException<AssistantConversationListResult>(failure);

        public Task<AssistantConversationCreationResult> CreateAsync(
            Guid buyerUserId,
            long tokenVersion,
            Guid sessionId,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<AssistantConversationHistoryResult> GetHistoryAsync(
            Guid conversationId,
            Guid buyerUserId,
            long tokenVersion,
            Guid sessionId,
            AssistantConversationHistoryQuery query,
            CancellationToken cancellationToken) => Task.FromException<AssistantConversationHistoryResult>(failure);
    }
}
