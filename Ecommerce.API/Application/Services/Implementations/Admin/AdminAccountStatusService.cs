using System.Data;
using Ecommerce_Backend.Application.Services.Implementations.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Admin;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Domain.Entities.Identity;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Ecommerce_Backend.Application.Services.Implementations.Admin;

public sealed class AdminAccountStatusService(
    ApplicationDbContext dbContext,
    UserManager<ApplicationUser> userManager,
    IAuthSessionService authSessionService,
    ILogger<AdminAccountStatusService> logger) : IAdminAccountStatusService
{
    public async Task<AdminAccountStatusResult> SetStatusAsync(
        Guid actorId,
        long actorTokenVersion,
        Guid targetId,
        bool isActive,
        string? reason,
        CancellationToken cancellationToken)
    {
        try
        {
            await using var transaction = await dbContext.Database.BeginTransactionAsync(
                IsolationLevel.Serializable, cancellationToken);

            var actor = await dbContext.Users
                .Where(user => user.Id == actorId)
                .Select(user => new { user.IsActive, user.TokenVersion })
                .SingleOrDefaultAsync(cancellationToken);

            if (actor is null || !actor.IsActive || actor.TokenVersion != actorTokenVersion)
            {
                return AdminAccountStatusResult.UnauthorizedActor;
            }

            var adminRole = userManager.NormalizeName(UserRoles.Admin);
            var actorIsAdmin = await dbContext.UserRoles
                .Where(membership => membership.UserId == actorId)
                .AnyAsync(membership => dbContext.Roles.Any(
                    role => role.Id == membership.RoleId && role.NormalizedName == adminRole),
                    cancellationToken);

            if (!actorIsAdmin)
            {
                return AdminAccountStatusResult.ForbiddenActor;
            }

            cancellationToken.ThrowIfCancellationRequested();
            var target = await userManager.FindByIdAsync(targetId.ToString("D"));
            cancellationToken.ThrowIfCancellationRequested();

            if (target is null)
            {
                return AdminAccountStatusResult.TargetNotFound;
            }

            var roles = await userManager.GetRolesAsync(target);
            cancellationToken.ThrowIfCancellationRequested();

            if (roles.Contains(UserRoles.Admin, StringComparer.OrdinalIgnoreCase) ||
                (!roles.Contains(UserRoles.Buyer, StringComparer.OrdinalIgnoreCase) &&
                 !roles.Contains(UserRoles.Supplier, StringComparer.OrdinalIgnoreCase)))
            {
                return AdminAccountStatusResult.TargetNotFound;
            }

            if (target.IsActive == isActive)
            {
                await transaction.CommitAsync(cancellationToken);
                return AdminAccountStatusResult.Succeeded;
            }

            var previousIsActive = target.IsActive;
            target.IsActive = isActive;

            if (!isActive)
            {
                target.TokenVersion = checked(target.TokenVersion + 1);
            }

            var updated = await userManager.UpdateAsync(target);
            cancellationToken.ThrowIfCancellationRequested();

            if (!updated.Succeeded)
            {
                if (updated.Errors.Any(error =>
                    error.Code == userManager.ErrorDescriber.ConcurrencyFailure().Code))
                {
                    return AdminAccountStatusResult.Conflict;
                }

                throw new InvalidOperationException("Identity rejected the account status update.");
            }

            if (!isActive)
            {
                await authSessionService.RevokeAllUserSessionsAsync(
                    targetId, AuthSessionService.IneligibleReason, cancellationToken);
            }

            dbContext.AdminAccountStatusAudits.Add(new AdminAccountStatusAudit
            {
                Id = Guid.NewGuid(),
                TargetUserId = targetId,
                ActorUserId = actorId,
                PreviousIsActive = previousIsActive,
                NewIsActive = isActive,
                OccurredAtUtc = DateTimeOffset.UtcNow,
                Reason = isActive ? null : reason
            });

            await dbContext.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return AdminAccountStatusResult.Succeeded;
        }
        catch (DbUpdateConcurrencyException)
        {
            return AdminAccountStatusResult.Conflict;
        }
        catch (SqlException exception) when (exception.Number == 1205)
        {
            return AdminAccountStatusResult.Conflict;
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: 1205 })
        {
            return AdminAccountStatusResult.Conflict;
        }
        catch (Exception exception) when (
            !cancellationToken.IsCancellationRequested &&
            SqlServerAvailability.IsUnavailable(
                exception is DbUpdateException { InnerException: not null } updateException
                    ? updateException.InnerException!
                    : exception))
        {
            logger.LogWarning(exception, "The database is unavailable during an Admin account status update.");
            return AdminAccountStatusResult.DatabaseUnavailable;
        }
    }
}
