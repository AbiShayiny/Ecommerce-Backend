namespace Ecommerce_Backend.Application.Services.Interfaces.Admin;

public interface IAdminAccountStatusService
{
    Task<AdminAccountStatusResult> SetStatusAsync(
        Guid actorId,
        long actorTokenVersion,
        Guid targetId,
        bool isActive,
        string? reason,
        CancellationToken cancellationToken);
}

public enum AdminAccountStatusResult
{
    Succeeded,
    UnauthorizedActor,
    ForbiddenActor,
    TargetNotFound,
    Conflict,
    DatabaseUnavailable
}
