namespace Ecommerce_Backend.Infrastructure.ExternalServices.AI;

public sealed class GeminiOptions
{
    public const string SectionName = "Gemini";
    public const string ApiKeyEnvironmentVariable = "GEMINI_API_KEY";
    public const string DefaultModel = "gemini-2.5-flash";
    public const string DefaultEndpoint = "https://generativelanguage.googleapis.com/v1beta";

    public string? ApiKey { get; set; }
    public string Model { get; set; } = DefaultModel;
    public string Endpoint { get; set; } = DefaultEndpoint;
    public int TimeoutSeconds { get; set; } = 30;
}
