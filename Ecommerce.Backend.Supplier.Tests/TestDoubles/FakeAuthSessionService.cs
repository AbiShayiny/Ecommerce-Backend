using Ecommerce_Backend.Application.Services.Interfaces.Auth;

namespace Ecommerce.Backend.Supplier.Tests.TestDoubles;

internal sealed class FakeAuthSessionService : IAuthSessionService
{
    internal bool RejectSessionCreation { get; set; }
    internal bool SessionValidationResult { get; set; } = true;
    internal int CreateSessionCalls { get; private set; }

    public Task<AuthSessionCredentials?> CreateSessionAsync(
        Guid userId, string expectedRole, string expectedSecurityStamp,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        CreateSessionCalls++;
        if (RejectSessionCreation || userId == Guid.Empty || string.IsNullOrWhiteSpace(expectedSecurityStamp))
        {
            return Task.FromResult<AuthSessionCredentials?>(null);
        }

        var now = DateTimeOffset.UtcNow;
        return Task.FromResult<AuthSessionCredentials?>(new AuthSessionCredentials
        {
            SessionId = Guid.NewGuid(),
            UserId = userId,
            Role = expectedRole,
            TokenVersion = 0,
            RefreshCredential = new string('a', 43),
            IdleExpiresAtUtc = now.AddHours(1),
            AbsoluteExpiresAtUtc = now.AddDays(1)
        });
    }

    public Task<RefreshTokenRotationResult> RotateRefreshTokenAsync(
        string? refreshCredential, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(new RefreshTokenRotationResult { Status = RefreshTokenRotationStatus.Rejected });
    }

    public Task<bool> ValidateSessionAsync(
        Guid sessionId, Guid userId, string expectedRole, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(SessionValidationResult);
    }

    public Task<bool> RevokeSessionAsync(string? refreshCredential, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(false);
    }

    public Task RevokeAllUserSessionsAsync(
        Guid userId, byte revocationReason, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.CompletedTask;
    }

    public Task<bool> RecordActivityAsync(
        Guid sessionId, Guid userId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(SessionValidationResult);
    }
}
