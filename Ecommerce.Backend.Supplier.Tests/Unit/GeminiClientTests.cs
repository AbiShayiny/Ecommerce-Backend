using System.Net;
using System.Net.Http.Headers;
using Ecommerce_Backend.Application.Services.Interfaces.Chatbot;
using Ecommerce_Backend.Controllers.Chatbot;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Infrastructure.ExternalServices.AI;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace Ecommerce.Backend.Supplier.Tests.Unit;

public sealed class GeminiClientTests
{
    [Fact]
    public async Task SendsGenerateContentRequestAndReadsAssistantText()
    {
        using var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("{\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"Live Gemini answer\"}]}}]}")
        });
        using var http = new HttpClient(handler);
        var client = new GeminiClient(http, Options.Create(new GeminiOptions
        {
            ApiKey = "synthetic-test-key",
            Model = "gemini-test-model"
        }), NullLogger<GeminiClient>.Instance);

        var result = await client.GenerateAsync([new GeminiTurn("Buyer", "Hello")], default);

        Assert.Equal(GeminiGenerationStatus.Succeeded, result.Status);
        Assert.Equal("Live Gemini answer", result.Text);
        Assert.Equal("https://generativelanguage.googleapis.com/v1beta/models/gemini-test-model:generateContent", handler.Request!.RequestUri!.ToString());
        Assert.Equal("synthetic-test-key", handler.Request.Headers.GetValues("x-goog-api-key").Single());
    }

    [Fact]
    public async Task MissingApiKeyFailsClosedWithoutSendingARequest()
    {
        using var handler = new StubHandler(_ => throw new InvalidOperationException("must not send"));
        using var http = new HttpClient(handler);
        var client = new GeminiClient(http, Options.Create(new GeminiOptions()), NullLogger<GeminiClient>.Instance);

        var result = await client.GenerateAsync([new GeminiTurn("Buyer", "Hello")], default);

        Assert.Equal(GeminiGenerationStatus.MissingConfiguration, result.Status);
        Assert.Null(handler.Request);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, GeminiGenerationStatus.InvalidConfiguration)]
    [InlineData(HttpStatusCode.Forbidden, GeminiGenerationStatus.InvalidConfiguration)]
    [InlineData(HttpStatusCode.NotFound, GeminiGenerationStatus.Unavailable)]
    [InlineData(HttpStatusCode.TooManyRequests, GeminiGenerationStatus.RateLimited)]
    [InlineData(HttpStatusCode.ServiceUnavailable, GeminiGenerationStatus.Unavailable)]
    public async Task MapsGeminiProviderFailuresWithoutExposingProviderDetails(
        HttpStatusCode responseStatus, GeminiGenerationStatus expected)
    {
        using var handler = new StubHandler(_ => new HttpResponseMessage(responseStatus));
        using var http = new HttpClient(handler);
        var client = new GeminiClient(http, Options.Create(new GeminiOptions { ApiKey = "synthetic-test-key" }), NullLogger<GeminiClient>.Instance);

        var result = await client.GenerateAsync([new GeminiTurn("Buyer", "Hello")], default);

        Assert.Equal(expected, result.Status);
        Assert.Null(result.Text);
    }

    [Fact]
    public async Task EmptyOrBlockedGeminiResponseIsNotReturnedAsAssistantText()
    {
        using var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("{\"candidates\":[]}")
        });
        using var http = new HttpClient(handler);
        var client = new GeminiClient(http, Options.Create(new GeminiOptions { ApiKey = "synthetic-test-key" }), NullLogger<GeminiClient>.Instance);

        var result = await client.GenerateAsync([new GeminiTurn("Buyer", "Hello")], default);

        Assert.Equal(GeminiGenerationStatus.EmptyResponse, result.Status);
        Assert.Null(result.Text);
    }

    [Fact]
    public void AssistantEndpointIsBuyerOnly()
    {
        var authorize = Assert.Single(typeof(AssistantController)
            .GetCustomAttributes(typeof(AuthorizeAttribute), false).Cast<AuthorizeAttribute>());
        Assert.Equal(UserRoles.Buyer, authorize.Roles);
    }

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> response) : HttpMessageHandler
    {
        public HttpRequestMessage? Request { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Request = request;
            return Task.FromResult(response(request));
        }
    }
}
