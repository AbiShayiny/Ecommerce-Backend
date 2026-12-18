namespace Ecommerce_Backend.Infrastructure.ExternalServices.Email;

public sealed class PasswordResetOptions
{
    public const string SectionName = "PasswordReset";
    public const int DefaultTokenLifetimeMinutes = 30;

    public int TokenLifetimeMinutes { get; set; } = DefaultTokenLifetimeMinutes;
    public string FrontendResetUrl { get; set; } = string.Empty;

    public bool IsValid(out string error)
    {
        if (TokenLifetimeMinutes is < 5 or > 1440)
        {
            error = "PasswordReset:TokenLifetimeMinutes must be between 5 and 1440.";
            return false;
        }

        if (!Uri.TryCreate(FrontendResetUrl, UriKind.Absolute, out var url) ||
            !string.Equals(url.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ||
            string.IsNullOrWhiteSpace(url.Host))
        {
            error = "PasswordReset:FrontendResetUrl must be an absolute HTTPS URL.";
            return false;
        }

        error = string.Empty;
        return true;
    }
}
