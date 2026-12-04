using Ecommerce_Backend.Application.DTOs.Auth;

namespace Ecommerce_Backend.Application.Services.Interfaces.Auth;

public interface ISupplierReapplicationCredentialVerifier
{
    Task<SupplierReapplicationCredentialResult> VerifyAsync(
        string email,
        string password,
        CancellationToken cancellationToken);
}
