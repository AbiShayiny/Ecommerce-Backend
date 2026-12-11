using System.Data;
using Ecommerce_Backend.Application.DTOs.Buyer;
using Ecommerce_Backend.Application.Repositories.Interfaces.Buyer;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using BuyerEntity = Ecommerce_Backend.Domain.Entities.Buyer.Buyer;

namespace Ecommerce_Backend.Application.Repositories.Implementations.Buyer;

public sealed class BuyerRepository(ApplicationDbContext dbContext) : IBuyerRepository
{
    public Task<BuyerProfileResponse?> FindProfileAsync(Guid applicationUserId, CancellationToken cancellationToken) =>
        OwnedProfile(applicationUserId).SingleOrDefaultAsync(cancellationToken);

    internal IQueryable<BuyerProfileResponse> OwnedProfile(Guid applicationUserId) =>
        from buyer in dbContext.Buyers.AsNoTracking()
        join user in dbContext.Users.AsNoTracking() on buyer.ApplicationUserId equals user.Id
        where buyer.ApplicationUserId == applicationUserId
        select new BuyerProfileResponse(buyer.FullName, user.Email, buyer.Phone, buyer.Address, buyer.District);

    public async Task<BuyerProfileUpdateResult> ReplaceProfileAsync(
        Guid applicationUserId, long tokenVersion, Guid sessionId, UpdateBuyerProfileRequest request, byte[] expectedVersion, CancellationToken cancellationToken)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(
            IsolationLevel.Serializable, cancellationToken);

        // Use the account, role, and Buyer lock order shared by session validation and Checkout.
        var user = await dbContext.Users.FromSqlInterpolated($"""
            SELECT * FROM [dbo].[AspNetUsers] WITH (UPDLOCK, HOLDLOCK) WHERE [Id] = {applicationUserId}
            """).AsNoTracking().SingleOrDefaultAsync(cancellationToken);
        if (user is null || !user.IsActive || user.TokenVersion != tokenVersion ||
            (user.LockoutEnabled && user.LockoutEnd >= DateTimeOffset.UtcNow))
        {
            return new(null, IsIneligible: true);
        }

        var roles = await (from membership in dbContext.UserRoles
                           join role in dbContext.Roles on membership.RoleId equals role.Id
                           where membership.UserId == applicationUserId
                           select role.Name).ToListAsync(cancellationToken);
        if (roles.Count != 1 || roles[0] != UserRoles.Buyer)
        {
            return new(null, IsIneligible: true);
        }

        var buyer = await LockProfile(applicationUserId).SingleOrDefaultAsync(cancellationToken);
        if (buyer is null)
        {
            return new(null);
        }

        var now = DateTime.UtcNow;
        var session = await dbContext.AuthSessions.FromSqlInterpolated($"""
            SELECT * FROM [dbo].[AuthSessions] WITH (UPDLOCK, HOLDLOCK)
            WHERE [Id] = {sessionId} AND [UserId] = {applicationUserId}
            """).AsNoTracking().SingleOrDefaultAsync(cancellationToken);
        if (session is null || session.Role != UserRoles.Buyer || session.RevokedAtUtc.HasValue ||
            session.IdleExpiresAtUtc <= now || session.AbsoluteExpiresAtUtc <= now)
            return new(null, IsUnauthorized: true);

        var current = new BuyerProfileResponse(buyer.FullName, user.Email, buyer.Phone, buyer.Address, buyer.District);
        if (!System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(
            BuyerProfileVersion.Calculate(current), expectedVersion))
        {
            return new(null, IsStale: true);
        }

        if (buyer.ReplaceProfile(request.FullName, request.Phone, request.Address, request.District))
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return new(new BuyerProfileResponse(buyer.FullName, user.Email, buyer.Phone, buyer.Address, buyer.District));
    }

    internal IQueryable<BuyerEntity> LockProfile(Guid applicationUserId) =>
        dbContext.Buyers.FromSqlInterpolated($"""
            SELECT * FROM [dbo].[Buyers] WITH (UPDLOCK, HOLDLOCK) WHERE [ApplicationUserId] = {applicationUserId}
            """);

    public async Task AddAsync(
        BuyerEntity buyer,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(buyer);

        await dbContext.Buyers.AddAsync(buyer, cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);
    }
}
