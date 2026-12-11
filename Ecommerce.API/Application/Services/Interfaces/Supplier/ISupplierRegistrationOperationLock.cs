namespace Ecommerce_Backend.Application.Services.Interfaces.Supplier;

/// <summary>Exclusive coordination for one complete registration operation, including both NIC documents.</summary>
public interface ISupplierRegistrationOperationLock
{
    /// <summary>
    /// Returns an exclusively owned handle, or null for immediate contention. The caller
    /// must dispose the handle after all protected work. Infrastructure failures remain
    /// exceptions and cancellation propagates as OperationCanceledException. Windows
    /// local storage only; the synchronous filesystem open cannot be interrupted.
    /// </summary>
    ValueTask<SupplierRegistrationOperationLockLease?> TryAcquireAsync(Guid operationId, CancellationToken cancellationToken);

    /// <summary>
    /// Verifies provider-issued live ownership across scopes of the same implementation.
    /// The owner must retain its lease until every borrowed operation has completed.
    /// </summary>
    bool IsCurrentOwner(SupplierRegistrationOperationLockToken token);
}
