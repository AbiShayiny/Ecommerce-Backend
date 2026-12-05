using Ecommerce_Backend.Application.DTOs.Admin;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using System.Security.Claims;

namespace Ecommerce_Backend.Application.Services.Interfaces.Admin;

public interface IAdminProductImageModerationService
{
    Task<AdminProductImageModerationResult> ModerateAsync(
        int productId,
        int imageId,
        ClaimsPrincipal principal,
        AuthenticatedJwtAccount admin,
        Guid sessionId,
        AdminProductImageModerationRequest request,
        CancellationToken cancellationToken);
}

public sealed record AdminProductImageModerationResult(
    AdminProductImageModerationStatus Status,
    AdminProductImageModerationResponse? Response = null);

public enum AdminProductImageModerationStatus
{
    Moderated,
    InvalidRequest,
    Unauthorized,
    Forbidden,
    NotFound,
    Conflict,
    DatabaseUnavailable,
    StorageUnavailable,
    Failed,
    OutcomeUnknown
}
