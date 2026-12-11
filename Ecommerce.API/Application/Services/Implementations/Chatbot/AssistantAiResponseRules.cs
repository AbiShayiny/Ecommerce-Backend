using System.Text.RegularExpressions;

namespace Ecommerce_Backend.Application.Services.Implementations.Chatbot;

internal static class AssistantAiResponseRules
{
    public const int MaximumContentLength = 4000;

    private static readonly Regex UrlOrMarkupPattern = new(
        @"https?://|www\.|[<>]",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static bool TryNormalizeContent(string? content, out string normalized)
    {
        normalized = content?.Trim() ?? string.Empty;
        return normalized.Length > 0 && normalized.Length <= MaximumContentLength &&
            !UrlOrMarkupPattern.IsMatch(normalized) &&
            normalized.All(character => !char.IsControl(character) || character is '\r' or '\n' or '\t');
    }
}
