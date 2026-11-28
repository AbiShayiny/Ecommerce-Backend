using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Ecommerce_Backend.Infrastructure.Data;

public sealed class AuthSessionCleanupService(
    IServiceScopeFactory scopeFactory,
    ILogger<AuthSessionCleanupService> logger) : BackgroundService
{
    private const int BatchSize = 500;
    private const int RetentionDays = 7;
    private static readonly TimeSpan CleanupInterval = TimeSpan.FromMinutes(5);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(CleanupInterval);

        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                try
                {
                    await DeleteEligibleSessionsAsync(stoppingToken);
                }
                catch (SqlException) when (stoppingToken.IsCancellationRequested)
                {
                    return;
                }
                catch (SqlException exception)
                {
                    logger.LogWarning(
                        "Authentication session cleanup failed with SQL Server error {ErrorNumber}. "
                        + "Cleanup will retry on a later cycle.",
                        exception.Number);
                }
                catch (TimeoutException) when (stoppingToken.IsCancellationRequested)
                {
                    return;
                }
                catch (TimeoutException)
                {
                    logger.LogWarning(
                        "Authentication session cleanup timed out. Cleanup will retry on a later cycle.");
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Normal application shutdown.
        }
    }

    private async Task DeleteEligibleSessionsAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var cutoff = await dbContext.Database.SqlQuery<DateTime>($"""
            SELECT DATEADD(day, {-RetentionDays}, SYSUTCDATETIME()) AS [Value]
            """).SingleAsync(cancellationToken);

        var candidates = await dbContext.Database.SqlQuery<CleanupCandidate>($"""
            SELECT TOP ({BatchSize}) [Id], [UserId]
            FROM [dbo].[AuthSessions]
            WHERE [RevokedAtUtc] <= {cutoff}
                OR ([RevokedAtUtc] IS NULL
                    AND ([IdleExpiresAtUtc] <= {cutoff} OR [AbsoluteExpiresAtUtc] <= {cutoff}))
            ORDER BY CASE
                WHEN [RevokedAtUtc] IS NOT NULL THEN [RevokedAtUtc]
                WHEN [IdleExpiresAtUtc] <= [AbsoluteExpiresAtUtc] THEN [IdleExpiresAtUtc]
                ELSE [AbsoluteExpiresAtUtc]
            END, [Id];
            """).ToListAsync(cancellationToken);

        foreach (var candidate in candidates)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

            // Match the session service's user-first lock. The delete then locks
            // the session row and cascades to its refresh-token history.
            var lockedUserId = await dbContext.Database.SqlQuery<Guid?>($"""
                SELECT [Id] AS [Value] FROM [AspNetUsers] WITH (UPDLOCK, HOLDLOCK, INDEX([PK_AspNetUsers]))
                WHERE [Id] = {candidate.UserId}
                """).SingleOrDefaultAsync(cancellationToken);

            if (lockedUserId is null)
            {
                continue;
            }

            // A zero-row delete is expected if another worker took the candidate
            // or its terminal state changed after candidate selection.
            await dbContext.Database.ExecuteSqlInterpolatedAsync($"""
                DELETE FROM [dbo].[AuthSessions]
                WHERE [Id] = {candidate.Id} AND [UserId] = {candidate.UserId}
                    AND ([RevokedAtUtc] <= {cutoff}
                        OR ([RevokedAtUtc] IS NULL
                            AND ([IdleExpiresAtUtc] <= {cutoff} OR [AbsoluteExpiresAtUtc] <= {cutoff})));
                """, cancellationToken);

            await transaction.CommitAsync(cancellationToken);
        }
    }

    private sealed class CleanupCandidate
    {
        public Guid Id { get; set; }
        public Guid UserId { get; set; }
    }
}
