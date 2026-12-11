using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Ecommerce.Backend.Supplier.IntegrationTests.Infrastructure;

internal sealed class IntegrationProductImageCommitInterceptor : DbTransactionInterceptor
{
    private int _failBeforeCommit;
    private int _failAfterCommit;
    private int _failureCount;
    private CommitGate? _nextCommitGate;

    internal int FailureCount => Volatile.Read(ref _failureCount);

    internal void FailBeforeCommit()
    {
        if (Interlocked.CompareExchange(ref _failBeforeCommit, 1, 0) != 0)
        {
            throw new InvalidOperationException("A Product Image pre-commit failure is already armed.");
        }
    }

    internal void FailAfterCommit()
    {
        if (Interlocked.CompareExchange(ref _failAfterCommit, 1, 0) != 0)
        {
            throw new InvalidOperationException("A Product Image commit acknowledgment failure is already armed.");
        }
    }

    internal CommitGate PauseNextCommit()
    {
        var gate = new CommitGate();
        if (Interlocked.CompareExchange(ref _nextCommitGate, gate, null) is not null)
        {
            throw new InvalidOperationException("A Product Image commit pause is already armed.");
        }

        return gate;
    }

    public override async ValueTask<InterceptionResult> TransactionCommittingAsync(
        DbTransaction transaction,
        TransactionEventData eventData,
        InterceptionResult result,
        CancellationToken cancellationToken = default)
    {
        var gate = Interlocked.Exchange(ref _nextCommitGate, null);
        if (gate is not null)
        {
            gate.Reached.TrySetResult(true);
            await gate.Release.Task.WaitAsync(cancellationToken);
        }

        if (Interlocked.CompareExchange(ref _failBeforeCommit, 0, 1) == 1)
        {
            Interlocked.Increment(ref _failureCount);
            await transaction.RollbackAsync(cancellationToken);
            throw new InjectedIntegrationDatabaseFailureException(
                "Injected failure after SQL Server rolled back the Product Image transaction and before commit.");
        }

        return await base.TransactionCommittingAsync(transaction, eventData, result, cancellationToken);
    }

    public override Task TransactionCommittedAsync(
        DbTransaction transaction,
        TransactionEndEventData eventData,
        CancellationToken cancellationToken = default)
    {
        if (Interlocked.CompareExchange(ref _failAfterCommit, 0, 1) == 1)
        {
            Interlocked.Increment(ref _failureCount);
            return Task.FromException(new InjectedIntegrationDatabaseFailureException(
                "Injected failure after SQL Server committed the Product Image transaction."));
        }

        return base.TransactionCommittedAsync(transaction, eventData, cancellationToken);
    }

    internal sealed class CommitGate
    {
        internal TaskCompletionSource<bool> Reached { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Release { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
