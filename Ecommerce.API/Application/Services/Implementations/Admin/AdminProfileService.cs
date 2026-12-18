using System.Data;
using Ecommerce_Backend.Application.DTOs.Admin;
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

public sealed class AdminProfileService(
    ApplicationDbContext dbContext,
    UserManager<ApplicationUser> userManager,
    ILogger<AdminProfileService> logger) : IAdminProfileService
{
    public async Task<AdminProfileOperationResult> GetOwnProfileAsync(
        AuthenticatedJwtAccount account, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(account);
        cancellationToken.ThrowIfCancellationRequested();

        var user = await dbContext.Users.AsNoTracking()
            .SingleOrDefaultAsync(candidate => candidate.Id == account.UserId, cancellationToken);

        var eligibility = await CheckEligibilityAsync(user, account, cancellationToken);
        return eligibility ?? new(
            AdminProfileOperationOutcome.Succeeded, ToResponse(user!));
    }

    public async Task<AdminProfileOperationResult> UpdateOwnProfileAsync(
        AuthenticatedJwtAccount account,
        UpdateAdminProfileRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(account);
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        try
        {
            await using var transaction = await dbContext.Database.BeginTransactionAsync(
                IsolationLevel.Serializable, cancellationToken);

            var user = await dbContext.Users.FromSqlInterpolated($"""
                SELECT * FROM [dbo].[AspNetUsers] WITH (UPDLOCK, HOLDLOCK) WHERE [Id] = {account.UserId}
                """).SingleOrDefaultAsync(cancellationToken);

            var eligibility = await CheckEligibilityAsync(user, account, cancellationToken);
            if (eligibility is not null)
            {
                return eligibility;
            }

            if (string.Equals(user!.PhoneNumber, request.PhoneNumber, StringComparison.Ordinal))
            {
                await transaction.CommitAsync(cancellationToken);
                return new(AdminProfileOperationOutcome.Succeeded, ToResponse(user));
            }

            user.PhoneNumber = request.PhoneNumber;
            user.PhoneNumberConfirmed = false;

            var update = await userManager.UpdateAsync(user);
            cancellationToken.ThrowIfCancellationRequested();

            if (!update.Succeeded)
            {
                if (update.Errors.Any(error =>
                    error.Code == userManager.ErrorDescriber.ConcurrencyFailure().Code))
                {
                    return new(AdminProfileOperationOutcome.Conflict);
                }

                throw new InvalidOperationException("Identity rejected the Admin profile update.");
            }

            await transaction.CommitAsync(cancellationToken);
            return new(AdminProfileOperationOutcome.Succeeded, ToResponse(user));
        }
        catch (DbUpdateConcurrencyException)
        {
            return new(AdminProfileOperationOutcome.Conflict);
        }
        catch (SqlException exception) when (exception.Number == 1205)
        {
            return new(AdminProfileOperationOutcome.Conflict);
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: 1205 })
        {
            return new(AdminProfileOperationOutcome.Conflict);
        }
        catch (Exception exception) when (
            !cancellationToken.IsCancellationRequested &&
            SqlServerAvailability.IsUnavailable(
                exception is DbUpdateException { InnerException: not null } updateException
                    ? updateException.InnerException!
                    : exception))
        {
            logger.LogWarning(exception, "The database is unavailable during an Admin profile update.");
            return new(AdminProfileOperationOutcome.DatabaseUnavailable);
        }
    }

    private async Task<AdminProfileOperationResult?> CheckEligibilityAsync(
        ApplicationUser? user,
        AuthenticatedJwtAccount account,
        CancellationToken cancellationToken)
    {
        if (user is null)
        {
            return new(AdminProfileOperationOutcome.NotFound);
        }

        if (!user.IsActive || user.TokenVersion != account.TokenVersion)
        {
            return new(AdminProfileOperationOutcome.Unauthenticated);
        }

        var adminRole = userManager.NormalizeName(UserRoles.Admin);
        var roles = await (
            from membership in dbContext.UserRoles
            join role in dbContext.Roles on membership.RoleId equals role.Id
            where membership.UserId == user.Id
            select role.NormalizedName).ToListAsync(cancellationToken);

        if (roles.Count != 1 || roles[0] != adminRole)
        {
            return new(AdminProfileOperationOutcome.AccessDenied);
        }

        return null;
    }

    private static AdminProfileResponse ToResponse(ApplicationUser user) =>
        new(user.Id, user.Email, user.PhoneNumber, UserRoles.Admin, user.IsActive);
}
