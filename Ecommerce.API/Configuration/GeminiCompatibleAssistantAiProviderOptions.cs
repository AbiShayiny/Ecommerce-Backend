using System.Text.RegularExpressions;

namespace Ecommerce_Backend.Configuration;

/// <summary>
/// Server-side settings for an explicitly activated Gemini-compatible transport.
/// These options are intentionally not bound or registered by the application.
/// </summary>
public sealed class GeminiCompatibleAssistantAiProviderOptions
{
    public const string SectionName = "AssistantAi:Gemini";
    public const int MaximumTimeoutSeconds = 20;

    private static readonly Regex ModelNamePattern = new(
        "^[A-Za-z0-9][A-Za-z0-9._-]{0,127}$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public bool Enabled { get; init; }
    public string? ApiKey { get; init; }
    public string ApiBaseUrl { get; init; } = "https://generativelanguage.googleapis.com/v1beta/";
    public string? Model { get; init; }
    public int TimeoutSeconds { get; init; } = MaximumTimeoutSeconds;

    internal bool TryGetEndpoint(out Uri baseUri)
    {
        baseUri = default!;
        if (!Uri.TryCreate(ApiBaseUrl, UriKind.Absolute, out var parsed) ||
            parsed.Scheme != Uri.UriSchemeHttps ||
            !string.Equals(parsed.IdnHost, "generativelanguage.googleapis.com", StringComparison.OrdinalIgnoreCase) ||
            parsed.Port != 443 ||
            !string.IsNullOrEmpty(parsed.UserInfo) ||
            !string.IsNullOrEmpty(parsed.Query) ||
            !string.IsNullOrEmpty(parsed.Fragment) ||
            !parsed.AbsolutePath.EndsWith("/", StringComparison.Ordinal))
        {
            return false;
        }

        baseUri = parsed;
        return true;
    }

    internal bool HasValidModel =>
        !string.IsNullOrWhiteSpace(Model) && ModelNamePattern.IsMatch(Model);

    internal bool HasValidApiKey =>
        !string.IsNullOrWhiteSpace(ApiKey) &&
        ApiKey.Length <= 4096 &&
        !ApiKey.Any(char.IsControl);

    internal bool HasValidTimeout => TimeoutSeconds is > 0 and <= MaximumTimeoutSeconds;
}
