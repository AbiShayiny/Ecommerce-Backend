namespace Ecommerce_Backend.Application.DTOs.Auth;

public enum SupplierReapplicationCredentialOutcome
{
    Verified = 1,
    InvalidCredentials = 2,
    InactiveAccount = 3,
    WrongRole = 4
}

public sealed record SupplierReapplicationCredentialResult(
    SupplierReapplicationCredentialOutcome Outcome,
    Guid? ApplicationUserId = null);
