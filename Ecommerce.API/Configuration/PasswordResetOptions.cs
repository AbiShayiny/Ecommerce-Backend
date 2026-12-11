namespace Ecommerce_Backend.Configuration;

public sealed class PasswordResetOptions
{
    public const string SectionName = "PasswordReset";

    public string FrontendResetUrl { get; set; } = string.Empty;

    public static bool IsTrustedResetUrl(string? value)
    {
        return Uri.TryCreate(value, UriKind.Absolute, out var uri) &&
            string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) &&
            !string.IsNullOrWhiteSpace(uri.Host) &&
            string.IsNullOrEmpty(uri.UserInfo) &&
            string.IsNullOrEmpty(uri.Query) &&
            string.IsNullOrEmpty(uri.Fragment);
    }
}
