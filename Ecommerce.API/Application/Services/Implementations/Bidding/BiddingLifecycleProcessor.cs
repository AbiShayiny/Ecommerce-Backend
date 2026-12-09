using Ecommerce_Backend.Application.Repositories.Interfaces.Bidding;
using Ecommerce_Backend.Domain.Entities.Bidding;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Ecommerce_Backend.Application.Services.Implementations.Bidding;

public sealed class BiddingLifecycleProcessor(ApplicationDbContext db, IBiddingRequestRepository requests,
    BiddingNotificationWriter notifications, TimeProvider clock)
{
    public Task<long[]> ListDueAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        return db.BiddingLifecycleWork.AsNoTracking().Where(work => work.NextAtUtc <= now)
            .OrderBy(work => work.NextAtUtc).ThenBy(work => work.BiddingRequestId).Take(32)
            .Select(work => work.BiddingRequestId).ToArrayAsync(ct);
    }

    public async Task ProcessAsync(long id, CancellationToken ct)
    {
        await using var transaction = await requests.BeginWriteAsync(ct);
        var request = await requests.FindForUpdateAsync(id, ct);
        var work = await db.BiddingLifecycleWork.SingleOrDefaultAsync(row => row.BiddingRequestId == id, ct);
        var now = clock.GetUtcNow().ToUniversalTime();
        if (request is null || work?.NextAtUtc is not { } due || due > now)
            return;

        await ProcessLockedAsync(request, work, now, ct);
        await requests.SaveAsync(ct);
        await transaction.CommitAsync(ct);
    }

    private async Task ProcessLockedAsync(BiddingRequest request, BiddingLifecycleWork work, DateTimeOffset now, CancellationToken ct)
    {
        if (request.Status is BiddingRequestStatus.Draft or BiddingRequestStatus.Cancelled ||
            request.StartAtUtc is not { } start || request.EndAtUtc is not { } end)
        {
            work.NextAtUtc = null;
            return;
        }

        if (now < start)
        {
            work.NextAtUtc = start;
            return;
        }

        var policy = await db.ReverseBiddingSettingsVersions.AsNoTracking()
            .SingleOrDefaultAsync(policy => policy.Id == request.SettingsVersionId, ct);
        if (now < end)
        {
            if (!work.OpeningHandled)
            {
                await notifications.RequestEventAsync(request.Id, "opened", "Bidding opened",
                    "Suppliers can now submit quotations for your request.", start, ct);
                work.OpeningHandled = true;
            }
            work.NextAtUtc = end;
            if (policy is { EnableDeadlineReminders: true, ReminderBeforeMinutes: > 0 } && work.RemindedDeadlineUtc != end)
            {
                var reminderAt = end > DateTimeOffset.MinValue.AddMinutes(policy.ReminderBeforeMinutes)
                    ? end.AddMinutes(-policy.ReminderBeforeMinutes) : start;
                if (reminderAt > now)
                {
                    work.NextAtUtc = reminderAt;
                }
                else
                {
                    await notifications.RequestEventAsync(request.Id, $"reminder:{end.UtcTicks}", "Bidding deadline approaching",
                        "The current bidding deadline is approaching.", now, ct, notifyParticipants: true);
                    work.RemindedDeadlineUtc = end;
                }
            }
            return;
        }

        if (!work.ClosureHandled)
        {
            await notifications.RequestEventAsync(request.Id, "closed", "Bidding closed",
                "The quotation window closed.", end, ct, notifyParticipants: true);
            work.ClosureHandled = true;
        }
        work.NextAtUtc = null;
        if (request.Status is BiddingRequestStatus.Awarded or BiddingRequestStatus.Expired)
            return;

        var deadline = BiddingRequestService.AddDeadlineMinutes(end, policy?.AwardWindowMinutes);
        if (deadline is not { } awardDeadline)
            return;
        if (awardDeadline > now)
        {
            work.NextAtUtc = awardDeadline;
            return;
        }

        request.Expire(now);
        await notifications.RequestEventAsync(request.Id, "expired", "Award window expired",
            "The award selection window ended without an award.", now, ct, notifyParticipants: true);
    }
}

public sealed class BiddingLifecycleWorker(IServiceScopeFactory scopeFactory, TimeProvider clock, ILogger<BiddingLifecycleWorker> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(15), clock);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await using var batch = scopeFactory.CreateAsyncScope();
                var due = await batch.ServiceProvider.GetRequiredService<BiddingLifecycleProcessor>().ListDueAsync(stoppingToken);
                foreach (var id in due)
                {
                    stoppingToken.ThrowIfCancellationRequested();
                    try
                    {
                        await using var scope = scopeFactory.CreateAsyncScope();
                        await scope.ServiceProvider.GetRequiredService<BiddingLifecycleProcessor>().ProcessAsync(id, stoppingToken);
                    }
                    catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
                    {
                        logger.LogWarning(exception, "Bidding lifecycle processing failed for request {RequestId}.", id);
                    }
                }
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning(exception, "Bidding lifecycle work could not be read.");
            }
        }
    }
}
