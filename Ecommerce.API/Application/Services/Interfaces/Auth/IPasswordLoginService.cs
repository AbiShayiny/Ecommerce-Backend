using System.Threading;
using System.Threading.Tasks;
using Ecommerce_Backend.Application.DTOs.Auth;

namespace Ecommerce_Backend.Application.Services.Interfaces.Auth;

public interface IPasswordLoginService
{
    /// <summary>
    /// Authenticates an eligible Admin or Supplier using email and password.
    /// Buyer password login is not supported.
    /// </summary>
    /// <returns>
    /// A <see cref="LoginResponse"/> on successful authentication, or
    /// <see langword="null"/> for an expected authentication denial.
    /// </returns>
    /// <remarks>
    /// Infrastructure failures and cancellation propagate to the caller.
    /// Supplier authentication must remain denied until authoritative Supplier
    /// approval verification is available.
    /// </remarks>
    Task<LoginResponse?> LoginAsync(
        LoginRequest request,
        CancellationToken cancellationToken = default);
}
