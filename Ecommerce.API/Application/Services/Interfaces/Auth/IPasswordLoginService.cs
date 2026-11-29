using System;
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
    /// A <see cref="PasswordLoginResult"/> after successful authentication and
    /// session commit, or
    /// <see langword="null"/> for an expected authentication denial.
    /// </returns>
    /// <remarks>
    /// Infrastructure failures and cancellation propagate to the caller.
    /// Supplier authentication must remain denied until authoritative Supplier
    /// approval verification is available.
    /// </remarks>
    Task<PasswordLoginResult?> LoginAsync(
        LoginRequest request,
        CancellationToken cancellationToken = default);
}

public sealed class PasswordLoginResult
{
    public required LoginResponse Response { get; init; }

    /// <summary>
    /// The refresh credential for the HttpOnly cookie. Never serialize it into
    /// an API response body or write it to logs.
    /// </summary>
    public required string RefreshCredential { get; init; }

    public required DateTimeOffset RefreshExpiresAtUtc { get; init; }
}
