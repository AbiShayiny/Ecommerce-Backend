namespace Ecommerce_Backend.Domain.Entities.Bidding;

public sealed class BiddingRequestExtension
{
    private BiddingRequestExtension() { }

    public long Id { get; private set; }
    public long BiddingRequestId { get; private set; }
    public int ExtensionNumber { get; private set; }
    public int ExtensionMinutes { get; private set; }
    public DateTimeOffset PreviousEndAtUtc { get; private set; }
    public DateTimeOffset NewEndAtUtc { get; private set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }

    public static BiddingRequestExtension Create(long requestId, int extensionNumber,
        int extensionMinutes, DateTimeOffset previousEndAtUtc,
        DateTimeOffset newEndAtUtc, DateTimeOffset createdAtUtc)
    {
        if (requestId <= 0) throw new ArgumentOutOfRangeException(nameof(requestId));
        if (extensionNumber <= 0) throw new ArgumentOutOfRangeException(nameof(extensionNumber));
        if (extensionMinutes <= 0) throw new ArgumentOutOfRangeException(nameof(extensionMinutes));
        if (newEndAtUtc <= previousEndAtUtc ||
            newEndAtUtc - previousEndAtUtc != TimeSpan.FromMinutes(extensionMinutes))
            throw new ArgumentException("The recorded extension must match the deadline change.");

        return new BiddingRequestExtension
        {
            BiddingRequestId = requestId,
            ExtensionNumber = extensionNumber,
            ExtensionMinutes = extensionMinutes,
            PreviousEndAtUtc = previousEndAtUtc.ToUniversalTime(),
            NewEndAtUtc = newEndAtUtc.ToUniversalTime(),
            CreatedAtUtc = createdAtUtc.ToUniversalTime()
        };
    }
}
