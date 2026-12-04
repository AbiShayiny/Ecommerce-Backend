namespace Ecommerce.Backend.Supplier.Tests.TestDoubles;

internal sealed class TrackingFileStream(string path, List<string> events)
    : FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose)
{
    internal int Disposals;
    internal Exception? Failure;
    internal Action? BeforeDispose;
    public override async ValueTask DisposeAsync()
    {
        Disposals++;
        try { BeforeDispose?.Invoke(); }
        finally { await base.DisposeAsync(); }
        events.Add("lease");
        if (Failure is not null) throw Failure;
    }
}
