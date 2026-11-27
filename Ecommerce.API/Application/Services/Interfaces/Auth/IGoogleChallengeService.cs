using System;
using System.Threading;
using System.Threading.Tasks;

namespace Ecommerce_Backend.Application.Services.Interfaces.Auth;

public interface IGoogleChallengeService
{
    /// <summary>
    /// Creates and persists a challenge before returning its raw values and UTC expiry.
    /// </summary>
    Task<GoogleChallengeCreationResult> CreateAsync(
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Attempts to consume an unexpired challenge using the nonce from a verified
    /// Google ID token and the browser-binding value supplied by the caller.
    /// </summary>
    /// <returns>
    /// True if the challenge was consumed. False if either value is invalid
    /// or no unexpired challenge matches both values.
    /// </returns>
    /// <remarks>
    /// Persistence failures and cancellation propagate to the caller.
    /// </remarks>
    Task<bool> TryConsumeAsync(
        string? verifiedNonce,
        string? browserBindingValue,
        CancellationToken cancellationToken = default);
}

public sealed class GoogleChallengeCreationResult
{
    public required string Nonce { get; init; }
    public required string BrowserBindingValue { get; init; }
    public required DateTimeOffset ExpiresAtUtc { get; init; }
}
