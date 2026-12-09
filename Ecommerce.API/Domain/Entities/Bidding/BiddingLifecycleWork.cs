namespace Ecommerce_Backend.Domain.Entities.Bidding;

public sealed class BiddingLifecycleWork
{
    public long BiddingRequestId { get; init; }
    public DateTimeOffset? NextAtUtc { get; set; }
    public bool OpeningHandled { get; set; }
    public bool ClosureHandled { get; set; }
    public DateTimeOffset? RemindedDeadlineUtc { get; set; }
}
