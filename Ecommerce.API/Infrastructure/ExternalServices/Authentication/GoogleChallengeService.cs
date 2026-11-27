using System;
using System.Data;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using System.Transactions;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Ecommerce_Backend.Infrastructure.ExternalServices.Authentication;

public sealed class GoogleChallengeService : IGoogleChallengeService
{
    private const int RandomValueLength = 32;
    private const int EncodedValueLength = 43;
    private const int HashLength = 32;

    private readonly ApplicationDbContext _dbContext;

    public GoogleChallengeService(ApplicationDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<GoogleChallengeCreationResult> CreateAsync(
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        EnsureNoExistingTransaction();

        var nonceBytes = RandomNumberGenerator.GetBytes(RandomValueLength);
        var browserBindingBytes = RandomNumberGenerator.GetBytes(RandomValueLength);

        var nonceParameter = CreateHashParameter(
            "@NonceHash", SHA256.HashData(nonceBytes));
        var browserBindingParameter = CreateHashParameter(
            "@BrowserBindingHash", SHA256.HashData(browserBindingBytes));
        var expirationParameter = new SqlParameter("@ExpiresAtUtc", SqlDbType.DateTime2)
        {
            Direction = ParameterDirection.Output,
            Scale = 7
        };

        const string sql = """
            DECLARE @InsertedChallenge TABLE ([ExpiresAtUtc] datetime2(7) NOT NULL);

            INSERT INTO [dbo].[GoogleSignInChallenges]
                ([NonceHash], [BrowserBindingHash], [ExpiresAtUtc])
            OUTPUT INSERTED.[ExpiresAtUtc] INTO @InsertedChallenge ([ExpiresAtUtc])
            VALUES
                (@NonceHash, @BrowserBindingHash, DATEADD(MINUTE, 5, SYSUTCDATETIME()));

            SELECT @ExpiresAtUtc = [ExpiresAtUtc] FROM @InsertedChallenge;
            """;

        await using var transaction =
            await _dbContext.Database.BeginTransactionAsync(cancellationToken);

        await _dbContext.Database.ExecuteSqlRawAsync(
            sql,
            new object[] { nonceParameter, browserBindingParameter, expirationParameter },
            cancellationToken);

        if (expirationParameter.Value is not DateTime persistedExpiration)
        {
            throw new InvalidOperationException(
                "SQL Server did not return the Google sign-in challenge expiration.");
        }

        var expiresAtUtc = new DateTimeOffset(
            DateTime.SpecifyKind(persistedExpiration, DateTimeKind.Utc));

        await transaction.CommitAsync(cancellationToken);

        return new GoogleChallengeCreationResult
        {
            Nonce = WebEncoders.Base64UrlEncode(nonceBytes),
            BrowserBindingValue = WebEncoders.Base64UrlEncode(browserBindingBytes),
            ExpiresAtUtc = expiresAtUtc
        };
    }

    public async Task<bool> TryConsumeAsync(
        string? verifiedNonce,
        string? browserBindingValue,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var nonceHash = HashCanonicalValue(verifiedNonce);
        var browserBindingHash = HashCanonicalValue(browserBindingValue);

        if (nonceHash is null || browserBindingHash is null)
        {
            return false;
        }

        EnsureNoExistingTransaction();

        var nonceParameter = CreateHashParameter("@NonceHash", nonceHash);
        var browserBindingParameter = CreateHashParameter(
            "@BrowserBindingHash", browserBindingHash);
        var deletedCountParameter = new SqlParameter("@DeletedCount", SqlDbType.Int)
        {
            Direction = ParameterDirection.Output
        };

        const string sql = """
            DELETE FROM [dbo].[GoogleSignInChallenges]
            WHERE [NonceHash] = @NonceHash
              AND [BrowserBindingHash] = @BrowserBindingHash
              AND [ExpiresAtUtc] > SYSUTCDATETIME();

            SET @DeletedCount = @@ROWCOUNT;
            """;

        await using var transaction =
            await _dbContext.Database.BeginTransactionAsync(cancellationToken);

        await _dbContext.Database.ExecuteSqlRawAsync(
            sql,
            new object[] { nonceParameter, browserBindingParameter, deletedCountParameter },
            cancellationToken);

        if (deletedCountParameter.Value is not int deletedCount ||
            deletedCount is < 0 or > 1)
        {
            throw new InvalidOperationException(
                "Unexpected row count when consuming a Google sign-in challenge.");
        }

        await transaction.CommitAsync(cancellationToken);
        return deletedCount == 1;
    }

    private static byte[]? HashCanonicalValue(string? value)
    {
        if (value is null || value.Length != EncodedValueLength)
        {
            return null;
        }

        byte[] decoded;

        try
        {
            decoded = WebEncoders.Base64UrlDecode(value);
        }
        catch (FormatException)
        {
            return null;
        }

        if (decoded.Length != RandomValueLength ||
            !string.Equals(WebEncoders.Base64UrlEncode(decoded), value, StringComparison.Ordinal))
        {
            return null;
        }

        return SHA256.HashData(decoded);
    }

    private static SqlParameter CreateHashParameter(string name, byte[] hash)
    {
        return new SqlParameter(name, SqlDbType.Binary, HashLength)
        {
            Value = hash
        };
    }

    private void EnsureNoExistingTransaction()
    {
        var database = _dbContext.Database;

        if (database.CurrentTransaction is not null ||
            database.GetEnlistedTransaction() is not null ||
            Transaction.Current is not null)
        {
            throw new InvalidOperationException(
                "Google sign-in challenge persistence requires an independent transaction boundary.");
        }
    }
}
