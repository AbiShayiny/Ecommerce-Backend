using Ecommerce_Backend.Application.DTOs.Admin;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;

namespace Ecommerce_Backend.Application.Services.Interfaces.Admin;

public interface IAdminProfileReadService
{
    Task<AdminProfileReadResult> GetOwnProfileAsync(
        AuthenticatedJwtAccount account, CancellationToken cancellationToken);
}

public sealed record AdminProfileReadResult(
    AdminProfileReadOutcome Outcome,
    AdminProfileResponse? Profile = null);

public enum AdminProfileReadOutcome
{
    Succeeded,
    Unauthenticated,
    AccessDenied
}
