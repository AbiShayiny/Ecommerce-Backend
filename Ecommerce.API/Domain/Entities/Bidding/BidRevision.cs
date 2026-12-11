namespace Ecommerce_Backend.Domain.Entities.Bidding;

public sealed class BidRevision
{
    private BidRevision() { }

    internal BidRevision(int number, DateTimeOffset timestamp, string snapshot, string? reason)
    {
        RevisionNumber = number;
        RevisedAtUtc = timestamp;
        Snapshot = snapshot;
        Reason = reason;
    }

    public long Id { get; private set; }
    public long SupplierBidId { get; private set; }
    public int RevisionNumber { get; private set; }
    public DateTimeOffset RevisedAtUtc { get; private set; }
    public string Snapshot { get; private set; } = null!;
    public string? Reason { get; private set; }
}
