using System;
using System.Data;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Ecommerce_Backend.Infrastructure.Data;

public sealed class GoogleChallengeCleanupService : BackgroundService
{
    private const int BatchSize = 500;
    private static readonly TimeSpan CleanupInterval = TimeSpan.FromMinutes(5);

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<GoogleChallengeCleanupService> _logger;

    public GoogleChallengeCleanupService(
        IServiceScopeFactory scopeFactory,
        ILogger<GoogleChallengeCleanupService> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(CleanupInterval);

        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                try
                {
                    await DeleteExpiredChallengesAsync(stoppingToken);
                }
                catch (SqlException) when (stoppingToken.IsCancellationRequested)
                {
                    return;
                }
                catch (SqlException exception)
                {
                    _logger.LogWarning(
                        "Google challenge cleanup failed with SQL Server error {ErrorNumber}. "
                        + "Cleanup will retry on a later cycle.",
                        exception.Number);
                }
                catch (TimeoutException) when (stoppingToken.IsCancellationRequested)
                {
                    return;
                }
                catch (TimeoutException)
                {
                    _logger.LogWarning(
                        "Google challenge cleanup timed out. Cleanup will retry on a later cycle.");
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Normal application shutdown.
        }
    }

    private async Task DeleteExpiredChallengesAsync(CancellationToken cancellationToken)
    {
        await using var scope = _scopeFactory.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var batchSizeParameter = new SqlParameter("@BatchSize", SqlDbType.Int)
        {
            Value = BatchSize
        };

        const string sql = """
            WITH ExpiredChallenges AS
            (
                SELECT TOP (@BatchSize) [NonceHash]
                FROM [dbo].[GoogleSignInChallenges]
                WHERE [ExpiresAtUtc] <= SYSUTCDATETIME()
                ORDER BY [ExpiresAtUtc], [NonceHash]
            )
            DELETE FROM ExpiredChallenges;
            """;

        await dbContext.Database.ExecuteSqlRawAsync(
            sql,
            new object[] { batchSizeParameter },
            cancellationToken);
    }
}
