using System.Threading;
using System.Threading.Tasks;

namespace Ecommerce_Backend.Application.Services.Interfaces.Auth;

public interface IGoogleIdTokenValidator
{
    /// <summary>
    /// Verifies the supplied Google ID token and returns its required claims.
    /// </summary>
    /// <param name="credential">
    /// The original credential supplied by the caller, without modification.
    /// </param>
    /// <param name="cancellationToken">
    /// Cancels the caller's wait for verification.
    /// </param>
    /// <returns>
    /// The verified claims on success, or null if the credential is rejected.
    /// </returns>
    /// <remarks>
    /// Verification infrastructure failures and cancellation propagate to the caller.
    /// </remarks>
    Task<GoogleIdTokenVerificationResult?> VerifyAsync(
        string? credential,
        CancellationToken cancellationToken = default);
}

public sealed class GoogleIdTokenVerificationResult
{
    public required string GoogleSubjectId { get; init; }
    public required string VerifiedEmail { get; init; }
    public required string Nonce { get; init; }
    public string? GoogleName { get; init; }
}
