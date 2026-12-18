namespace Ecommerce_Backend.Application.DTOs.Auth;

public enum SupplierLoginOutcome
{
    Authenticated,
    Pending,
    Rejected,
    InvalidCredentials
}

public sealed record SupplierLoginResult(
    SupplierLoginOutcome Outcome,
    LoginResponse? LoginResponse = null,
    string? RejectionReason = null,
    [property: System.Text.Json.Serialization.JsonIgnore] string? RefreshCredential = null,
    [property: System.Text.Json.Serialization.JsonIgnore] DateTimeOffset? RefreshExpiresAtUtc = null,
    [property: System.Text.Json.Serialization.JsonIgnore] string? DiagnosticReasonCode = null);
