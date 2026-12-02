using System;
using System.Threading;
using System.Threading.Tasks;
using Ecommerce_Backend.Application.DTOs.Auth;

namespace Ecommerce_Backend.Application.Services.Interfaces.Auth;

public interface IGoogleBuyerSignInService
{
    /// <summary>
    /// Signs in an eligible Buyer using a verified Google credential and a
    /// successfully consumed browser-bound challenge.
    /// </summary>
    /// <param name="credential">
    /// The original Google credential supplied by the caller, without modification.
    /// </param>
    /// <param name="browserBindingValue">
    /// The browser-binding value supplied by the caller, or null if absent.
    /// </param>
    /// <param name="cancellationToken">
    /// Requests cancellation. Cancellation propagates to the caller, and
    /// in-flight operations observe it according to their own contracts.
    /// </param>
    /// <returns>
    /// The login response after successful authentication and any required
    /// account provisioning commit, or null for an expected rejection such as
    /// an invalid credential, an invalid or expired challenge, an email
    /// conflict, or an ineligible account.
    /// </returns>
    /// <remarks>
    /// Unexpected infrastructure failures propagate to the caller. An observed
    /// cancellation does not undo challenge consumption that has already committed.
    /// </remarks>
    Task<GoogleBuyerSignInResult?> SignInAsync(
        string? credential,
        string? browserBindingValue,
        CancellationToken cancellationToken = default);
}

public sealed record GoogleBuyerSignInResult(
    LoginResponse Response,
    string RefreshCredential,
    DateTimeOffset RefreshExpiresAtUtc);
