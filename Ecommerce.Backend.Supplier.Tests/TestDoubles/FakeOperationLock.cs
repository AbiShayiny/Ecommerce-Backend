using Ecommerce_Backend.Application.Services.Interfaces.Supplier;

namespace Ecommerce.Backend.Supplier.Tests.TestDoubles;

internal sealed class FakeOperationLock(List<string> events) : ISupplierRegistrationOperationLock
{
    private readonly object _issuer = new();
    internal readonly List<TrackingFileStream> Streams = new();
    internal Exception? DisposalFailure;
    internal Action? BeforeDispose;
    internal bool Busy;
    public ValueTask<SupplierRegistrationOperationLockLease?> TryAcquireAsync(Guid id, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (Busy) return ValueTask.FromResult<SupplierRegistrationOperationLockLease?>(null);
        var stream = new TrackingFileStream(Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".lock"), events)
        { Failure = DisposalFailure, BeforeDispose = BeforeDispose };
        Streams.Add(stream);
        return ValueTask.FromResult<SupplierRegistrationOperationLockLease?>(new(id, _issuer, stream));
    }
    public bool IsCurrentOwner(SupplierRegistrationOperationLockToken token) => token.IsActiveFor(_issuer);
}
