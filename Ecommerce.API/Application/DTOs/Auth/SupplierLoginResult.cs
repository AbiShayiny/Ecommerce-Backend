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
    string? RefreshCredential = null,
    DateTimeOffset? RefreshExpiresAtUtc = null);
