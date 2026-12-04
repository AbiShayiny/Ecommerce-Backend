using Ecommerce_Backend.Domain.Entities.Supplier;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SupplierEntity = Ecommerce_Backend.Domain.Entities.Supplier.Supplier;

namespace Ecommerce.Backend.Supplier.IntegrationTests.Infrastructure;

internal sealed class IntegrationReviewConcurrencyInterceptor : SaveChangesInterceptor
{
    private static readonly TimeSpan MaximumWait = TimeSpan.FromSeconds(25);
    private ReviewGate? _gate;

    internal void Arm(int supplierId)
    {
        if (supplierId <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(supplierId));
        }

        if (Interlocked.CompareExchange(ref _gate, new ReviewGate(supplierId), null) is not null)
        {
            throw new InvalidOperationException("A stale-review synchronization gate is already armed.");
        }
    }

    internal int Arrivals => Volatile.Read(ref _gate)?.ArrivalCount ?? 0;

    internal void Disarm() => Interlocked.Exchange(ref _gate, null);

    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        var gate = Volatile.Read(ref _gate);
        var context = eventData.Context;
        if (gate is null || context is null || !ContainsReviewFor(context, gate.SupplierId))
        {
            return await base.SavingChangesAsync(eventData, result, cancellationToken);
        }

        var arrival = Interlocked.Increment(ref gate.ArrivalCount);
        if (arrival == 2)
        {
            gate.BothArrived.TrySetResult();
        }
        else if (arrival > 2)
        {
            throw new InvalidOperationException("Unexpected extra review operation reached the concurrency gate.");
        }

        await gate.BothArrived.Task.WaitAsync(MaximumWait, cancellationToken);
        return await base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    private static bool ContainsReviewFor(DbContext context, int supplierId) =>
        context.ChangeTracker.Entries<SupplierEntity>().Any(entry =>
            entry.State == EntityState.Modified && entry.Entity.Id == supplierId) &&
        context.ChangeTracker.Entries<SupplierReviewHistory>().Any(entry =>
            entry.State == EntityState.Added && entry.Entity.SupplierId == supplierId);

    private sealed class ReviewGate(int supplierId)
    {
        internal int SupplierId { get; } = supplierId;
        internal int ArrivalCount;
        internal TaskCompletionSource BothArrived { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
