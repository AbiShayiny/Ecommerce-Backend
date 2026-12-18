using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Ecommerce_Backend.Application.Services.Interfaces.Chatbot;
using Microsoft.Extensions.Options;

namespace Ecommerce_Backend.Infrastructure.ExternalServices.AI;

public sealed class GeminiClient(
    HttpClient httpClient,
    IOptions<GeminiOptions> options,
    ILogger<GeminiClient> logger) : IGeminiClient
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private const string SystemInstruction = """
        You are the BIDLIFY Electronics Assistant for Sri Lanka. BIDLIFY is an electronics-only marketplace.
        The current MVP supports buyer Click & Collect from suppliers and Cash on Delivery (COD) only.
        There is no delivery service, online payment, or reverse bidding in the current MVP.
        BIDLIFY commission is 5% on eligible paid COD orders, but do not calculate or disclose private settlement details unless verified by an authorized backend response.
        Do not invent product availability, prices, order status, supplier information, payment status, or settlement status.
        If the user asks for live account or order data, explain that you can only verify it through the authenticated BIDLIFY account pages.
        Keep answers concise, helpful, and safe. Never claim that unavailable features exist.
        """;

    public async Task<GeminiGenerationResult> GenerateAsync(
        IReadOnlyList<GeminiTurn> turns, CancellationToken cancellationToken)
    {
        var configuration = options.Value;
        if (string.IsNullOrWhiteSpace(configuration.ApiKey))
        {
            return new(GeminiGenerationStatus.MissingConfiguration);
        }

        if (string.IsNullOrWhiteSpace(configuration.Model) ||
            !Uri.TryCreate(configuration.Endpoint, UriKind.Absolute, out var endpoint))
        {
            return new(GeminiGenerationStatus.InvalidConfiguration);
        }

        var request = new GeminiRequest(
            new GeminiSystemInstruction([new GeminiPart(SystemInstruction)]),
            turns.Select(turn => new GeminiContent(
                turn.Role == "Assistant" ? "model" : "user",
                [new GeminiPart(turn.Text)])).ToArray());

        using var httpRequest = new HttpRequestMessage(
            HttpMethod.Post,
            $"{endpoint.AbsoluteUri.TrimEnd('/')}/models/{Uri.EscapeDataString(configuration.Model)}:generateContent");
        httpRequest.Headers.Add("x-goog-api-key", configuration.ApiKey);
        httpRequest.Content = JsonContent.Create(request, options: JsonOptions);

        try
        {
            using var response = await httpClient.SendAsync(httpRequest, HttpCompletionOption.ResponseHeadersRead,
                cancellationToken);
            if (response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                return new(GeminiGenerationStatus.RateLimited);
            }

            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or
                HttpStatusCode.NotFound)
            {
                return new(response.StatusCode == HttpStatusCode.NotFound
                    ? GeminiGenerationStatus.Unavailable
                    : GeminiGenerationStatus.InvalidConfiguration);
            }

            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("Gemini request failed with status code {StatusCode}.", response.StatusCode);
                return new(GeminiGenerationStatus.Unavailable);
            }

            var payload = await response.Content.ReadFromJsonAsync<GeminiResponse>(JsonOptions, cancellationToken);
            var text = payload?.Candidates?.SelectMany(candidate => candidate.Content?.Parts ?? [])
                .Select(part => part.Text)
                .FirstOrDefault(value => !string.IsNullOrWhiteSpace(value))?.Trim();
            return string.IsNullOrWhiteSpace(text)
                ? new(GeminiGenerationStatus.EmptyResponse)
                : new(GeminiGenerationStatus.Succeeded, text);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new(GeminiGenerationStatus.Cancelled);
        }
        catch (HttpRequestException)
        {
            return new(GeminiGenerationStatus.Unavailable);
        }
        catch (JsonException)
        {
            return new(GeminiGenerationStatus.EmptyResponse);
        }
    }

    private sealed record GeminiRequest(
        GeminiSystemInstruction SystemInstruction,
        IReadOnlyList<GeminiContent> Contents);

    private sealed record GeminiSystemInstruction(IReadOnlyList<GeminiPart> Parts);
    private sealed record GeminiContent(string Role, IReadOnlyList<GeminiPart> Parts);
    private sealed record GeminiPart(string Text);

    private sealed class GeminiResponse
    {
        public List<GeminiCandidate>? Candidates { get; set; }
    }

    private sealed class GeminiCandidate
    {
        public GeminiContent? Content { get; set; }
    }
}
