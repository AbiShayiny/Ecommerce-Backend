using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Ecommerce.Backend.Supplier.IntegrationTests.Infrastructure;

internal sealed class IntegrationProductImageVerificationInterceptor : DbCommandInterceptor
{
    private int _failNextVerification;
    private VerificationObservation? _nextObservation;
    private VerificationGate? _nextGate;

    internal void FailNextVerification()
    {
        if (Interlocked.CompareExchange(ref _failNextVerification, 1, 0) != 0)
        {
            throw new InvalidOperationException("A Product Image verification failure is already armed.");
        }
    }

    internal VerificationObservation ObserveNextVerification()
    {
        var observation = new VerificationObservation();
        if (Interlocked.CompareExchange(ref _nextObservation, observation, null) is not null)
        {
            throw new InvalidOperationException("A Product Image verification observation is already armed.");
        }

        return observation;
    }

    internal VerificationGate PauseNextVerification()
    {
        var gate = new VerificationGate();
        if (Interlocked.CompareExchange(ref _nextGate, gate, null) is not null)
        {
            throw new InvalidOperationException("A Product Image verification pause is already armed.");
        }

        return gate;
    }

    public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<DbDataReader> result,
        CancellationToken cancellationToken = default)
    {
        if (!command.CommandText.Contains("ProductImagePersistenceVerification", StringComparison.Ordinal) &&
            !command.CommandText.Contains("ProductImageDeletionVerification", StringComparison.Ordinal) &&
            !command.CommandText.Contains("ProductImageReorderVerification", StringComparison.Ordinal) &&
            !command.CommandText.Contains("ProductImageModerationVerification", StringComparison.Ordinal))
        {
            return await base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }

        if (Interlocked.CompareExchange(ref _failNextVerification, 0, 1) == 1)
        {
            throw new InjectedIntegrationDatabaseFailureException(
                "Injected failure before Product Image persistence verification executed.");
        }

        var observation = Interlocked.Exchange(ref _nextObservation, null);
        var gate = Interlocked.Exchange(ref _nextGate, null);
        if (observation is null && gate is null)
        {
            return await base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }

        var sessionId = await ReadSessionIdAsync(command, cancellationToken);
        observation?.SessionId.TrySetResult(sessionId);
        if (gate is not null)
        {
            gate.SessionId.TrySetResult(sessionId);
            await gate.Release.Task.WaitAsync(cancellationToken);
        }

        return await base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
    }

    private static async Task<int> ReadSessionIdAsync(DbCommand interceptedCommand, CancellationToken cancellationToken)
    {
        var connection = interceptedCommand.Connection
            ?? throw new InvalidOperationException("Verification command has no database connection.");
        await using var sessionCommand = connection.CreateCommand();
        sessionCommand.Transaction = interceptedCommand.Transaction;
        sessionCommand.CommandText = "SELECT @@SPID";
        var value = await sessionCommand.ExecuteScalarAsync(cancellationToken);
        return Convert.ToInt32(value, System.Globalization.CultureInfo.InvariantCulture);
    }

    internal sealed class VerificationObservation
    {
        internal TaskCompletionSource<int> SessionId { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    internal sealed class VerificationGate
    {
        internal TaskCompletionSource<int> SessionId { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Release { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
