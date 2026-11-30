using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Ecommerce_Backend.Application.Services.Implementations.Auth;

public sealed class JwtAccountStateReader(
    ApplicationDbContext dbContext,
    ILogger<JwtAccountStateReader> logger) : IJwtAccountStateReader
{
    public async Task<JwtAccountState> CheckAsync(
        Guid userId, long tokenVersion, CancellationToken cancellationToken)
    {
        try
        {
            var isCurrent = await dbContext.Users.AnyAsync(
                user => user.Id == userId && user.IsActive && user.TokenVersion == tokenVersion,
                cancellationToken);

            return isCurrent ? JwtAccountState.Current : JwtAccountState.Rejected;
        }
        catch (Exception exception) when (
            !cancellationToken.IsCancellationRequested && SqlServerAvailability.IsUnavailable(exception))
        {
            logger.LogWarning(exception, "The database is unavailable during JWT account validation.");
            return JwtAccountState.DatabaseUnavailable;
        }
    }
}

internal static class SqlServerAvailability
{
    internal static bool IsUnavailable(Exception exception) =>
        exception is TimeoutException ||
        exception is SqlException sqlException &&
        sqlException.Number is -2 or 2 or 53 or 64 or 121 or 233
            or 10053 or 10054 or 10060 or 10061 or 11001
            or 10928 or 10929 or 40197 or 40501 or 40613;
}
