using System;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using System.Transactions;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Domain.Entities.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;

namespace Ecommerce_Backend.Infrastructure.Data;

public sealed class AuthSessionService(ApplicationDbContext dbContext) : IAuthSessionService
{
    private const int CredentialLength = 32;
    private const int EncodedCredentialLength = 43;
    private const int IdleDays = 7;
    private const int AbsoluteDays = 30;
    private const byte LogoutReason = 1;
    private const byte ReuseReason = 2;
    internal const byte PasswordResetReason = 3;
    private const byte IneligibleReason = 4;

    // Lock the user (and read role membership under held locks), then the
    // session, then the token. Locator reads run outside the transaction;
    // they only supply IDs and never authorize an operation.
    // Login must supply the stamp from the snapshot whose password it verified.
    // Reset must lock the user before changing the password and revoke sessions
    // on the same scoped context before it commits its transaction.

    public async Task<AuthSessionCredentials?> CreateSessionAsync(
        Guid userId, string expectedRole, string expectedSecurityStamp,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (userId == Guid.Empty || expectedRole != UserRoles.Admin ||
            string.IsNullOrWhiteSpace(expectedSecurityStamp))
        {
            return null;
        }

        EnsureIndependentTransaction();
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        var user = await LockUserAsync(userId, cancellationToken);
        if (user is null ||
            !string.Equals(user.SecurityStamp, expectedSecurityStamp, StringComparison.Ordinal) ||
            !await HasAdminRoleAsync(userId, cancellationToken))
        {
            return null;
        }

        var now = await GetUtcNowAsync(cancellationToken);
        if (!IsEligible(user, now))
        {
            return null;
        }

        var session = new AuthSession
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            CreatedAtUtc = now,
            LastActivityAtUtc = now,
            IdleExpiresAtUtc = now.AddDays(IdleDays),
            AbsoluteExpiresAtUtc = now.AddDays(AbsoluteDays)
        };
        var (credential, hash) = GenerateCredential();
        RequireOneRow(await dbContext.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO [dbo].[AuthSessions]
                ([Id], [UserId], [CreatedAtUtc], [LastActivityAtUtc], [IdleExpiresAtUtc], [AbsoluteExpiresAtUtc])
            VALUES
                ({session.Id}, {session.UserId}, {session.CreatedAtUtc}, {session.LastActivityAtUtc},
                 {session.IdleExpiresAtUtc}, {session.AbsoluteExpiresAtUtc});
            """, cancellationToken));
        await InsertTokenAsync(session.Id, hash, now, cancellationToken);

        // A failure while committing can leave the outcome unknown. Do not
        // return credentials or retry the operation when commit throws.
        await transaction.CommitAsync(cancellationToken);
        return CreateCredentials(session, credential, user.TokenVersion);
    }

    public async Task<RefreshTokenRotationResult> RotateRefreshTokenAsync(
        string? refreshCredential, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var hash = HashCanonicalCredential(refreshCredential);
        if (hash is null)
        {
            return new() { Status = RefreshTokenRotationStatus.Rejected };
        }

        EnsureIndependentTransaction();
        var owner = await FindTokenOwnerAsync(hash, cancellationToken);
        if (owner is null)
        {
            return new() { Status = RefreshTokenRotationStatus.Rejected };
        }

        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        var user = await LockUserAsync(owner.Value.UserId, cancellationToken);
        if (user is null)
        {
            return new() { Status = RefreshTokenRotationStatus.Rejected };
        }

        var hasAdminRole = await HasAdminRoleAsync(user.Id, cancellationToken);
        var session = await LockSessionAsync(owner.Value.SessionId, user.Id, cancellationToken);
        if (session is null)
        {
            return new() { Status = RefreshTokenRotationStatus.Rejected };
        }

        var token = await LockTokenAsync(hash, session.Id, cancellationToken);
        var now = await GetUtcNowAsync(cancellationToken);
        if (token is null || !IsUsable(session, now))
        {
            return new() { Status = RefreshTokenRotationStatus.Rejected };
        }

        if (token.ConsumedAtUtc.HasValue)
        {
            await RevokeLockedSessionAsync(session.Id, now, ReuseReason, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return new() { Status = RefreshTokenRotationStatus.ReuseDetected };
        }

        if (!hasAdminRole || !IsEligible(user, now))
        {
            await RevokeLockedSessionAsync(session.Id, now, IneligibleReason, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return new() { Status = RefreshTokenRotationStatus.Rejected };
        }

        var (credential, replacementHash) = GenerateCredential();
        RequireOneRow(await dbContext.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE [dbo].[AuthRefreshTokens]
            SET [ConsumedAtUtc] = {now}
            WHERE [TokenHash] = {hash} AND [SessionId] = {session.Id} AND [ConsumedAtUtc] IS NULL;
            """, cancellationToken));
        await InsertTokenAsync(session.Id, replacementHash, now, cancellationToken);

        await transaction.CommitAsync(cancellationToken);
        return new()
        {
            Status = RefreshTokenRotationStatus.Rotated,
           Credentials = CreateCredentials(session, credential, user.TokenVersion)
        };
    }

    public async Task<bool> ValidateSessionAsync(
        Guid sessionId, Guid userId, string expectedRole,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (sessionId == Guid.Empty || userId == Guid.Empty || expectedRole != UserRoles.Admin)
        {
            return false;
        }

        EnsureIndependentTransaction();
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        var user = await LockUserAsync(userId, cancellationToken);
        if (user is null || !await HasAdminRoleAsync(userId, cancellationToken))
        {
            return false;
        }

        var session = await LockSessionAsync(sessionId, userId, cancellationToken);
        var now = await GetUtcNowAsync(cancellationToken);
        return session is not null && IsUsable(session, now) && IsEligible(user, now);
    }

    public async Task<bool> RevokeSessionAsync(
        string? refreshCredential, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var hash = HashCanonicalCredential(refreshCredential);
        if (hash is null)
        {
            return false;
        }

        EnsureIndependentTransaction();
        var owner = await FindTokenOwnerAsync(hash, cancellationToken);
        if (owner is null)
        {
            return false;
        }

        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        if (await LockUserAsync(owner.Value.UserId, cancellationToken) is null)
        {
            return false;
        }

        var session = await LockSessionAsync(owner.Value.SessionId, owner.Value.UserId, cancellationToken);
        if (session is null || await LockTokenAsync(hash, session.Id, cancellationToken) is null)
        {
            return false;
        }

        var now = await GetUtcNowAsync(cancellationToken);
        if (!IsUsable(session, now))
        {
            return false;
        }

        await RevokeLockedSessionAsync(session.Id, now, LogoutReason, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    public async Task RevokeAllUserSessionsAsync(
        Guid userId, byte revocationReason, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (revocationReason is < LogoutReason or > IneligibleReason)
        {
            throw new ArgumentOutOfRangeException(nameof(revocationReason));
        }

        if (dbContext.Database.CurrentTransaction is not null)
        {
            await RevokeUserSessionsWithinTransactionAsync(userId, revocationReason, cancellationToken);
            return;
        }

        EnsureIndependentTransaction();
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        await RevokeUserSessionsWithinTransactionAsync(userId, revocationReason, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task<bool> RecordActivityAsync(
        Guid sessionId, Guid userId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (sessionId == Guid.Empty || userId == Guid.Empty)
        {
            return false;
        }

        EnsureIndependentTransaction();
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        var user = await LockUserAsync(userId, cancellationToken);
        if (user is null || !await HasAdminRoleAsync(userId, cancellationToken))
        {
            return false;
        }

        var session = await LockSessionAsync(sessionId, userId, cancellationToken);
        var now = await GetUtcNowAsync(cancellationToken);
        if (session is null || !IsUsable(session, now) || !IsEligible(user, now))
        {
            return false;
        }

        var renewedUntil = now.AddDays(IdleDays);
        RequireOneRow(await dbContext.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE [dbo].[AuthSessions]
            SET [LastActivityAtUtc] = CASE WHEN [LastActivityAtUtc] < {now}
                    THEN {now} ELSE [LastActivityAtUtc] END,
                [IdleExpiresAtUtc] = CASE
                    WHEN [AbsoluteExpiresAtUtc] < {renewedUntil} THEN [AbsoluteExpiresAtUtc]
                    WHEN [IdleExpiresAtUtc] < {renewedUntil} THEN {renewedUntil}
                    ELSE [IdleExpiresAtUtc] END
            WHERE [Id] = {sessionId} AND [UserId] = {userId} AND [RevokedAtUtc] IS NULL
              AND [IdleExpiresAtUtc] > {now} AND [AbsoluteExpiresAtUtc] > {now};
            """, cancellationToken));
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    internal async Task<ApplicationUser?> LockAdminForPasswordResetAsync(
        Guid userId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (dbContext.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("Password reset requires a caller-owned transaction.");
        }

        if (dbContext.ChangeTracker.Entries<ApplicationUser>().Any(entry => entry.Entity.Id == userId))
        {
            throw new InvalidOperationException("Password reset requires a fresh account snapshot.");
        }

        var user = await LockUserAsync(userId, cancellationToken);
        if (user is null || !await HasAdminRoleAsync(userId, cancellationToken))
        {
            return null;
        }

        dbContext.Users.Attach(user);
        return user;
    }

    private Task<ApplicationUser?> LockUserAsync(Guid userId, CancellationToken cancellationToken) =>
        dbContext.Users.FromSqlInterpolated($"""
            SELECT * FROM [AspNetUsers] WITH (UPDLOCK, HOLDLOCK) WHERE [Id] = {userId}
            """).AsNoTracking().SingleOrDefaultAsync(cancellationToken);

    private async Task<bool> HasAdminRoleAsync(Guid userId, CancellationToken cancellationToken)
    {
        var roles = await dbContext.Database.SqlQuery<string>($"""
            SELECT [r].[Name] AS [Value]
            FROM [AspNetUserRoles] AS [ur] WITH (HOLDLOCK)
            INNER JOIN [AspNetRoles] AS [r] WITH (HOLDLOCK) ON [r].[Id] = [ur].[RoleId]
            WHERE [ur].[UserId] = {userId}
            """).ToListAsync(cancellationToken);
        return roles.Count == 1 && roles[0] == UserRoles.Admin;
    }

    private Task<AuthSession?> LockSessionAsync(
        Guid sessionId, Guid userId, CancellationToken cancellationToken) =>
        dbContext.AuthSessions.FromSqlInterpolated($"""
            SELECT * FROM [dbo].[AuthSessions] WITH (UPDLOCK, HOLDLOCK)
            WHERE [Id] = {sessionId} AND [UserId] = {userId}
            """).AsNoTracking().SingleOrDefaultAsync(cancellationToken);

    private Task<AuthRefreshToken?> LockTokenAsync(
        byte[] hash, Guid sessionId, CancellationToken cancellationToken) =>
        dbContext.AuthRefreshTokens.FromSqlInterpolated($"""
            SELECT * FROM [dbo].[AuthRefreshTokens] WITH (UPDLOCK, HOLDLOCK)
            WHERE [TokenHash] = {hash} AND [SessionId] = {sessionId}
            """).AsNoTracking().SingleOrDefaultAsync(cancellationToken);

    private async Task<(Guid SessionId, Guid UserId)?> FindTokenOwnerAsync(
        byte[] hash, CancellationToken cancellationToken)
    {
        var owner = await (
            from token in dbContext.AuthRefreshTokens
            join session in dbContext.AuthSessions on token.SessionId equals session.Id
            where token.TokenHash == hash
            select new { SessionId = session.Id, session.UserId })
            .SingleOrDefaultAsync(cancellationToken);
        return owner is null ? null : (owner.SessionId, owner.UserId);
    }

    private async Task InsertTokenAsync(
        Guid sessionId, byte[] hash, DateTime now, CancellationToken cancellationToken)
    {
        RequireOneRow(await dbContext.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO [dbo].[AuthRefreshTokens] ([TokenHash], [SessionId], [IssuedAtUtc])
            SELECT {hash}, {sessionId}, {now}
            WHERE NOT EXISTS (
                SELECT 1 FROM [dbo].[AuthRefreshTokens] WITH (UPDLOCK, HOLDLOCK)
                WHERE [TokenHash] = {hash});
            """, cancellationToken));
    }

    private async Task RevokeLockedSessionAsync(
        Guid sessionId, DateTime now, byte reason, CancellationToken cancellationToken)
    {
        RequireOneRow(await dbContext.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE [dbo].[AuthSessions]
            SET [RevokedAtUtc] = {now}, [RevocationReason] = {reason}
            WHERE [Id] = {sessionId} AND [RevokedAtUtc] IS NULL
              AND [IdleExpiresAtUtc] > {now} AND [AbsoluteExpiresAtUtc] > {now};
            """, cancellationToken));
    }

    private async Task RevokeUserSessionsWithinTransactionAsync(
        Guid userId, byte reason, CancellationToken cancellationToken)
    {
        if (userId == Guid.Empty || await LockUserAsync(userId, cancellationToken) is null)
        {
            return;
        }

        var now = await GetUtcNowAsync(cancellationToken);
        var updated = await dbContext.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE [dbo].[AuthSessions]
            SET [RevokedAtUtc] = {now}, [RevocationReason] = {reason}
            WHERE [UserId] = {userId} AND [RevokedAtUtc] IS NULL
              AND [IdleExpiresAtUtc] > {now} AND [AbsoluteExpiresAtUtc] > {now};
            """, cancellationToken);
        if (updated < 0)
        {
            throw new InvalidOperationException("SQL Server did not report the session revocation count.");
        }
    }

    private async Task<DateTime> GetUtcNowAsync(CancellationToken cancellationToken)
    {
        var now = await dbContext.Database.SqlQueryRaw<DateTime>("SELECT SYSUTCDATETIME() AS [Value]")
            .SingleAsync(cancellationToken);
        return DateTime.SpecifyKind(now, DateTimeKind.Utc);
    }

    private static bool IsUsable(AuthSession session, DateTime now) =>
        !session.RevokedAtUtc.HasValue && session.IdleExpiresAtUtc > now &&
        session.AbsoluteExpiresAtUtc > now;

    private static bool IsEligible(ApplicationUser user, DateTime now) =>
        user.IsActive && (!user.LockoutEnabled || user.LockoutEnd is null ||
            user.LockoutEnd.Value < new DateTimeOffset(now));

    private static AuthSessionCredentials CreateCredentials(
    AuthSession session,
    string credential,
    long tokenVersion) =>
    new()
    {
        SessionId = session.Id,
        UserId = session.UserId,
        Role = UserRoles.Admin,
        TokenVersion = tokenVersion,
        RefreshCredential = credential,
        IdleExpiresAtUtc = new DateTimeOffset(session.IdleExpiresAtUtc),
        AbsoluteExpiresAtUtc = new DateTimeOffset(session.AbsoluteExpiresAtUtc)
    };
    private static (string Credential, byte[] Hash) GenerateCredential()
    {
        var bytes = RandomNumberGenerator.GetBytes(CredentialLength);
        try
        {
            return (WebEncoders.Base64UrlEncode(bytes), SHA256.HashData(bytes));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
        }
    }

    private static byte[]? HashCanonicalCredential(string? credential)
    {
        if (credential is null || credential.Length != EncodedCredentialLength)
        {
            return null;
        }

        byte[] bytes;
        try
        {
            bytes = WebEncoders.Base64UrlDecode(credential);
        }
        catch (FormatException)
        {
            return null;
        }

        try
        {
            return bytes.Length == CredentialLength &&
                string.Equals(WebEncoders.Base64UrlEncode(bytes), credential, StringComparison.Ordinal)
                ? SHA256.HashData(bytes)
                : null;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
        }
    }

    private static void RequireOneRow(int affectedRows)
    {
        if (affectedRows != 1)
        {
            throw new InvalidOperationException("Unexpected row count for an authentication session update.");
        }
    }

    private void EnsureIndependentTransaction()
    {
        var database = dbContext.Database;
        if (database.CurrentTransaction is not null || database.GetEnlistedTransaction() is not null ||
            System.Transactions.Transaction.Current is not null)
        {
            throw new InvalidOperationException("This session operation requires its own transaction.");
        }
    }
}
