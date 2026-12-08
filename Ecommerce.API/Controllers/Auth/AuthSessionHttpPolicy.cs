namespace Ecommerce_Backend.Controllers.Auth;

internal static class AuthSessionHttpPolicy
{
    internal const string RefreshCookieName = "__Host-refresh";
    internal static bool IsTrustedRequest(HttpRequest request, IConfiguration configuration)
    {
        var csrf = request.Headers["X-CSRF-Protection"];
        var allowedOrigin = configuration["AuthSession:AllowedOrigin"];
        var requestOrigin = request.Headers.Origin;
        return csrf.Count == 1 && string.Equals(csrf[0], "1", StringComparison.Ordinal) &&
            requestOrigin.Count == 1 &&
            Uri.TryCreate(allowedOrigin, UriKind.Absolute, out var origin) &&
            origin.Scheme == Uri.UriSchemeHttps && !string.IsNullOrEmpty(origin.Host) &&
            string.IsNullOrEmpty(origin.UserInfo) &&
            string.Equals(allowedOrigin, origin.GetLeftPart(UriPartial.Authority), StringComparison.Ordinal) &&
            string.Equals(requestOrigin[0], allowedOrigin, StringComparison.Ordinal);
    }
    internal static CookieOptions CreateRefreshCookieOptions(DateTimeOffset? expiresAtUtc = null) => new()
    {
        Secure = true, HttpOnly = true, SameSite = SameSiteMode.Strict, Path = "/", Expires = expiresAtUtc
    };
    internal static void WriteRefreshCookie(HttpResponse response, string credential, DateTimeOffset expiresAtUtc) =>
        response.Cookies.Append(RefreshCookieName, credential, CreateRefreshCookieOptions(expiresAtUtc));
}
