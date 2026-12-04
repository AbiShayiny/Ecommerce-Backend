using System.Data;
using Ecommerce_Backend.Application.DTOs.Admin;
using Ecommerce_Backend.Application.Services.Implementations.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Admin;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Configuration;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Domain.Entities.Identity;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Ecommerce_Backend.Application.Services.Implementations.Admin;

public sealed class AdminProfileUpdateService(
    ApplicationDbContext dbContext,
    UserManager<ApplicationUser> userManager,
    ILogger<AdminProfileUpdateService> logger) : IAdminProfileUpdateService
{
    public async Task<AdminProfileUpdateResult> UpdateOwnProfileAsync(
        AuthenticatedJwtAccount account,
        Guid sessionId,
        UpdateAdminProfileRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(account);
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        if (account.UserId == Guid.Empty || account.TokenVersion < 0 || sessionId == Guid.Empty)
        {
            return new(AdminProfileUpdateOutcome.Unauthenticated);
        }

        try
        {
            await using var transaction = await dbContext.Database.BeginTransactionAsync(
                IsolationLevel.Serializable, cancellationToken);

            var user = await userManager.FindByIdAsync(account.UserId.ToString("D"));
            cancellationToken.ThrowIfCancellationRequested();
            if (user is null)
            {
                return new(AdminProfileUpdateOutcome.Unauthenticated);
            }

            var now = await GetUtcNowAsync(cancellationToken);
            if (!IsEligible(user, account.TokenVersion, now))
            {
                return new(AdminProfileUpdateOutcome.Unauthenticated);
            }

            if (!await HasExactlyAdminRoleAsync(account.UserId, cancellationToken))
            {
                return new(AdminProfileUpdateOutcome.Unauthenticated);
            }

            var session = await dbContext.AuthSessions
                .FromSqlInterpolated($"""
                    SELECT * FROM [dbo].[AuthSessions] WITH (HOLDLOCK)
                    WHERE [Id] = {sessionId} AND [UserId] = {account.UserId}
                    """)
                .AsNoTracking()
                .SingleOrDefaultAsync(cancellationToken);

            if (session is null || session.Role != UserRoles.Admin ||
                session.RevokedAtUtc.HasValue ||
                session.IdleExpiresAtUtc <= now || session.AbsoluteExpiresAtUtc <= now)
            {
                return new(AdminProfileUpdateOutcome.Unauthenticated);
            }

            if (string.Equals(user.PhoneNumber, request.PhoneNumber, StringComparison.Ordinal))
            {
                await transaction.CommitAsync(cancellationToken);
                return Succeeded(user);
            }

            var update = await userManager.SetPhoneNumberAsync(user, request.PhoneNumber);
            cancellationToken.ThrowIfCancellationRequested();
            if (!update.Succeeded)
            {
                if (update.Errors.Any(error =>
                    error.Code == userManager.ErrorDescriber.ConcurrencyFailure().Code))
                {
                    return new(AdminProfileUpdateOutcome.Conflict);
                }

                throw new InvalidOperationException("Identity rejected the Admin profile update.");
            }

            await transaction.CommitAsync(cancellationToken);
            return Succeeded(user);
        }
        catch (Exception exception) when (AdminProfileExceptionClassifier.IsConcurrencyConflict(exception))
        {
            return new(AdminProfileUpdateOutcome.Conflict);
        }
        catch (Exception exception) when (
            !cancellationToken.IsCancellationRequested &&
            AdminProfileExceptionClassifier.IsDatabaseUnavailable(exception))
        {
            logger.LogWarning("Admin profile update is temporarily unavailable.");
            return new(AdminProfileUpdateOutcome.DatabaseUnavailable);
        }
    }

    private async Task<bool> HasExactlyAdminRoleAsync(
        Guid userId, CancellationToken cancellationToken)
    {
        var roles = await dbContext.Database.SqlQuery<string>($"""
            SELECT [r].[Name] AS [Value]
            FROM [dbo].[AspNetUserRoles] AS [ur] WITH (HOLDLOCK)
            INNER JOIN [dbo].[AspNetRoles] AS [r] WITH (HOLDLOCK)
                ON [r].[Id] = [ur].[RoleId]
            WHERE [ur].[UserId] = {userId}
            """).ToListAsync(cancellationToken);

        return roles.Count == 1 && roles[0] == UserRoles.Admin;
    }

    private async Task<DateTime> GetUtcNowAsync(CancellationToken cancellationToken)
    {
        var now = await dbContext.Database.SqlQueryRaw<DateTime>(
            "SELECT SYSUTCDATETIME() AS [Value]")
            .SingleAsync(cancellationToken);
        return DateTime.SpecifyKind(now, DateTimeKind.Utc);
    }

    private static bool IsEligible(ApplicationUser user, long tokenVersion, DateTime now) =>
        user.IsActive && user.TokenVersion == tokenVersion &&
        (!user.LockoutEnabled || user.LockoutEnd is null ||
         user.LockoutEnd.Value < new DateTimeOffset(now));

    private static AdminProfileUpdateResult Succeeded(ApplicationUser user) => new(
        AdminProfileUpdateOutcome.Succeeded,
        new AdminProfileResponse(user.Id, user.Email, user.PhoneNumber, UserRoles.Admin, user.IsActive));
}
