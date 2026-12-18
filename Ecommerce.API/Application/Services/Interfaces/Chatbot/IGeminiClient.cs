namespace Ecommerce_Backend.Application.Services.Interfaces.Chatbot;

public interface IGeminiClient
{
    Task<GeminiGenerationResult> GenerateAsync(
        IReadOnlyList<GeminiTurn> turns, CancellationToken cancellationToken);
}

public sealed record GeminiTurn(string Role, string Text);

public enum GeminiGenerationStatus
{
    Succeeded,
    MissingConfiguration,
    InvalidConfiguration,
    RateLimited,
    Unavailable,
    EmptyResponse,
    Cancelled
}

public sealed record GeminiGenerationResult(
    GeminiGenerationStatus Status,
    string? Text = null);
