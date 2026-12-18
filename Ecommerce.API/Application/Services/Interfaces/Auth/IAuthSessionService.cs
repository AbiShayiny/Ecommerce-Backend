using System;
using System.Threading;
using System.Threading.Tasks;

namespace Ecommerce_Backend.Application.Services.Interfaces.Auth;

/// <summary>
/// Manages authentication sessions and opaque refresh credentials.
/// Persistence failures and cancellation propagate to the caller.
/// </summary>
public interface IAuthSessionService
{
    const byte PasswordResetReason = 3;

    /// <summary>
    /// Creates a session for an already authenticated user. Validates current
    /// account eligibility and the expected role, and atomically persists the
    /// session and the SHA-256 hash of its initial refresh credential.
    /// </summary>
    /// <param name="expectedSecurityStamp">
    /// The security stamp from the same account snapshot whose password was
    /// successfully verified. The caller must not read a fresh security stamp
    /// after password verification and use it as authentication evidence.
    /// If verification changes the stamp, including through automatic password
    /// rehashing, the caller must safely establish valid evidence or reject the
    /// attempt and require authentication again.
    /// </param>
    /// <returns>
    /// Credentials only after successful commit, or <see langword="null"/> for
    /// an expected authentication rejection, including a missing, blank, or
    /// mismatched security stamp or an ineligible account.
    /// </returns>
    /// <remarks>
    /// The service must acquire the user lock within its transaction and
    /// compare the expected stamp against the authoritative current database
    /// value while holding that lock. Session creation and password reset must
    /// follow the same user-first lock order. Password reset must revoke
    /// existing sessions in its own transaction before commit.
    /// Never log security stamps or expose them in API responses.
    /// Infrastructure failures and cancellation propagate to the caller.
    /// </remarks>
    Task<AuthSessionCredentials?> CreateSessionAsync(
        Guid userId,
        string expectedRole,
        string expectedSecurityStamp,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Checks session and account eligibility and atomically consumes the
    /// presented refresh credential and stores the replacement hash.
    /// Rotation leaves the inactivity deadline unchanged.
    /// </summary>
    /// <remarks>
    /// Reuse of a known consumed credential revokes the affected session.
    /// Replacement credentials and reuse outcomes are returned only after
    /// the corresponding transaction commits. Map rejection and reuse to the
    /// same generic API response.
    /// </remarks>
    Task<RefreshTokenRotationResult> RotateRefreshTokenAsync(
        string? refreshCredential,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Confirms that the session exists, belongs to the user, is unexpired and
    /// unrevoked, and that the account is currently eligible for the expected
    /// role. Leaves the inactivity deadline unchanged.
    /// </summary>
    Task<bool> ValidateSessionAsync(
        Guid sessionId,
        Guid userId,
        string expectedRole,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Revokes the session identified by the presented refresh credential.
    /// Returns true after a revocation commits, or false if the credential is
    /// missing or unknown or the session is already revoked.
    /// </summary>
    Task<bool> RevokeSessionAsync(
        string? refreshCredential,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Revokes all applicable sessions for a user after a security event.
    /// </summary>
    /// <remarks>
    /// If the current database context already has a transaction, this operation
    /// participates in it and leaves commit or rollback to the caller. Use the
    /// same scoped context as the password reset so both changes are atomic.
    /// </remarks>
    Task RevokeAllUserSessionsAsync(
        Guid userId,
        byte revocationReason,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Records qualifying authenticated user activity using SQL Server UTC and
    /// renews the seven-day inactivity window up to the absolute session expiry.
    /// Returns false for missing, mismatched, expired, or revoked sessions.
    /// </summary>
    /// <remarks>Call only for qualifying activity. Background refresh does not qualify.</remarks>
    Task<bool> RecordActivityAsync(
        Guid sessionId,
        Guid userId,
        CancellationToken cancellationToken = default);
}

public sealed class AuthSessionCredentials
{
    public required Guid SessionId { get; init; }
    public required Guid UserId { get; init; }
    public required string Role { get; init; }
    public required long TokenVersion { get; init; }

    /// <summary>
    /// The opaque credential for the HttpOnly cookie. Keep it out of response
    /// bodies, logs, and persistent storage.
    /// </summary>
    public required string RefreshCredential { get; init; }

    public required DateTimeOffset IdleExpiresAtUtc { get; init; }
    public required DateTimeOffset AbsoluteExpiresAtUtc { get; init; }
}

public sealed class RefreshTokenRotationResult
{
    public required RefreshTokenRotationStatus Status { get; init; }

    /// <summary>Replacement credentials are present only after successful rotation.</summary>
    public AuthSessionCredentials? Credentials { get; init; }
}

public enum RefreshTokenRotationStatus
{
    Rejected,
    Rotated,
    ReuseDetected
}
