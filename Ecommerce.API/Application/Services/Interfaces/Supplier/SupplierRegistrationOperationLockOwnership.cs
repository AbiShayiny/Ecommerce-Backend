namespace Ecommerce_Backend.Application.Services.Interfaces.Supplier;

/// <summary>Borrowed ownership evidence, not an authorization credential or a disposable lease.</summary>
public sealed class SupplierRegistrationOperationLockToken
{
    private readonly object _issuer;
    private readonly SupplierRegistrationOperationLockLease _lease;
    private int _active = 1;

    internal SupplierRegistrationOperationLockToken(
        Guid operationId, object issuer, SupplierRegistrationOperationLockLease lease)
    {
        OperationId = operationId;
        _issuer = issuer;
        _lease = lease;
    }

    public Guid OperationId { get; }

    internal bool IsActiveFor(object issuer)
    {
        return ReferenceEquals(_issuer, issuer) && Volatile.Read(ref _active) == 1 && _lease.IsHandleActive;
    }

    internal void Invalidate()
    {
        Interlocked.Exchange(ref _active, 0);
    }
}

/// <summary>
/// Owned only by the acquiring orchestrator, which must await all borrowed operations
/// before disposal. A one-time token check cannot prevent concurrent owner disposal.
/// </summary>
public sealed class SupplierRegistrationOperationLockLease : IAsyncDisposable
{
    private readonly FileStream _stream;
    private int _disposalStarted;

    internal SupplierRegistrationOperationLockLease(Guid operationId, object issuer, FileStream stream)
    {
        ArgumentNullException.ThrowIfNull(issuer);
        ArgumentNullException.ThrowIfNull(stream);
        _stream = stream;
        Token = new SupplierRegistrationOperationLockToken(operationId, issuer, this);
    }

    public SupplierRegistrationOperationLockToken Token { get; }

    internal bool IsHandleActive => Volatile.Read(ref _disposalStarted) == 0
        && !_stream.SafeFileHandle.IsClosed && !_stream.SafeFileHandle.IsInvalid;

    public ValueTask DisposeAsync()
    {
        // Invalidate before attempting release, including when stream disposal fails.
        Token.Invalidate();
        return Interlocked.Exchange(ref _disposalStarted, 1) == 0
            ? _stream.DisposeAsync()
            : ValueTask.CompletedTask;
    }
}
