using Ecommerce_Backend.Application.DTOs.Admin;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;

namespace Ecommerce_Backend.Application.Services.Interfaces.Admin;

public interface IAdminProfileUpdateService
{
    /// <summary>
    /// Updates the phone number for the authenticated Admin's own profile.
    /// </summary>
    /// <remarks>
    /// Identity concurrency protection detects overlapping writes that use the same stored version.
    /// Without a client version precondition such as ETag or If-Match, it cannot detect a request
    /// based on a stale client view after an earlier update has already committed.
    /// </remarks>
    Task<AdminProfileUpdateResult> UpdateOwnProfileAsync(
        AuthenticatedJwtAccount account,
        Guid sessionId,
        UpdateAdminProfileRequest request,
        CancellationToken cancellationToken);
}

public sealed record AdminProfileUpdateResult(
    AdminProfileUpdateOutcome Outcome,
    AdminProfileResponse? Profile = null);

public enum AdminProfileUpdateOutcome
{
    Succeeded,
    Unauthenticated,
    Conflict,
    DatabaseUnavailable
}
