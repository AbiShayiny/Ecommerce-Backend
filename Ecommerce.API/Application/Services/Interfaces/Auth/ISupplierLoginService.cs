using Ecommerce_Backend.Application.DTOs.Auth;

namespace Ecommerce_Backend.Application.Services.Interfaces.Auth;

public interface ISupplierLoginService
{
    Task<SupplierLoginResult> LoginAsync(
        LoginRequest request, CancellationToken cancellationToken = default);
}
