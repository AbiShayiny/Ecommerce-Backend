using Ecommerce_Backend.Domain.Entities.Supplier;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SupplierEntity = Ecommerce_Backend.Domain.Entities.Supplier.Supplier;

namespace Ecommerce.Backend.Supplier.IntegrationTests.Infrastructure;

internal sealed class IntegrationSupplierReapplicationReviewConcurrencyInterceptor : SaveChangesInterceptor
{
    private static readonly TimeSpan MaximumWait = TimeSpan.FromSeconds(25);
    private ReviewGate? _gate;

    internal void Arm(int supplierId)
    {
        if (supplierId <= 0 || Interlocked.CompareExchange(ref _gate, new ReviewGate(supplierId), null) is not null)
        {
            throw new InvalidOperationException("A Supplier reapplication review race is already armed or invalid.");
        }
    }

    internal Task WaitForStaleReviewAsync(CancellationToken cancellationToken = default)
    {
        var gate = Volatile.Read(ref _gate)
            ?? throw new InvalidOperationException("The Supplier reapplication review race is not armed.");
        return gate.ReviewReady.Task.WaitAsync(MaximumWait, cancellationToken);
    }

    internal void ReleaseStaleReview() => Volatile.Read(ref _gate)?.ReleaseReview.TrySetResult();

    internal void Disarm()
    {
        ReleaseStaleReview();
        Interlocked.Exchange(ref _gate, null);
    }

    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        var gate = Volatile.Read(ref _gate);
        if (gate is null || eventData.Context is not DbContext context || !ContainsReviewFor(context, gate.SupplierId))
        {
            return await base.SavingChangesAsync(eventData, result, cancellationToken);
        }

        if (Interlocked.Exchange(ref gate.ReviewPaused, 1) != 0)
        {
            throw new InvalidOperationException("More than one review reached the stale-review synchronization gate.");
        }

        gate.ReviewReady.TrySetResult();
        await gate.ReleaseReview.Task.WaitAsync(MaximumWait, cancellationToken);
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
        internal int ReviewPaused;
        internal TaskCompletionSource ReviewReady { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource ReleaseReview { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
