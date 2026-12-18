using Ecommerce_Backend.Application.DTOs.Admin;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;

namespace Ecommerce_Backend.Application.Services.Interfaces.Admin;

public interface IAdminProfileService
{
    Task<AdminProfileOperationResult> GetOwnProfileAsync(
        AuthenticatedJwtAccount account, CancellationToken cancellationToken);

    Task<AdminProfileOperationResult> UpdateOwnProfileAsync(
        AuthenticatedJwtAccount account,
        UpdateAdminProfileRequest request,
        CancellationToken cancellationToken);
}

public sealed record AdminProfileOperationResult(
    AdminProfileOperationOutcome Outcome,
    AdminProfileResponse? Profile = null);

public enum AdminProfileOperationOutcome
{
    Succeeded,
    Unauthenticated,
    AccessDenied,
    NotFound,
    Conflict,
    DatabaseUnavailable
}
