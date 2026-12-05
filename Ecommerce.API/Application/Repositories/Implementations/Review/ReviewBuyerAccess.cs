using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Ecommerce_Backend.Application.Repositories.Implementations.Review;

internal static class ReviewBuyerAccess
{
    internal enum Outcome { Authorized, Unauthorized, Forbidden }

    // The caller holds serializable isolation through the review write.
    internal static async Task<Outcome> CheckAsync(ApplicationDbContext db, AuthenticatedJwtAccount account,
        Guid sessionId, TimeProvider clock, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var accountCurrent = await db.Users.AnyAsync(user => user.Id == account.UserId &&
            user.IsActive && user.TokenVersion == account.TokenVersion &&
            (!user.LockoutEnabled || user.LockoutEnd == null || user.LockoutEnd < now), cancellationToken);
        if (!accountCurrent)
        {
            return Outcome.Unauthorized;
        }

        var roles = await (from membership in db.UserRoles
                           join role in db.Roles on membership.RoleId equals role.Id
                           where membership.UserId == account.UserId
                           select role.Name).Take(2).ToListAsync(cancellationToken);
        if (roles.Count != 1 || roles[0] != UserRoles.Buyer)
        {
            return Outcome.Forbidden;
        }

        var buyerExists = await db.Buyers.AnyAsync(buyer => buyer.ApplicationUserId == account.UserId, cancellationToken);
        var sessionCurrent = await db.AuthSessions.AnyAsync(session => session.Id == sessionId &&
            session.UserId == account.UserId && session.Role == UserRoles.Buyer &&
            session.RevokedAtUtc == null && session.IdleExpiresAtUtc > now.UtcDateTime &&
            session.AbsoluteExpiresAtUtc > now.UtcDateTime, cancellationToken);
        return buyerExists && sessionCurrent ? Outcome.Authorized : Outcome.Unauthorized;
    }
}
