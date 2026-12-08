namespace Ecommerce_Backend.Domain.Entities.Bidding;

public sealed class BiddingAward
{
    private readonly List<BiddingAwardItem> _items = [];

    private BiddingAward() { }

    public long Id { get; private set; }
    public long BiddingRequestId { get; private set; }
    public string Currency { get; private set; } = null!;
    public decimal TotalAmount { get; private set; }
    public DateTimeOffset AwardedAtUtc { get; private set; }
    public byte[] RowVersion { get; private set; } = [];
    public IReadOnlyCollection<BiddingAwardItem> Items => _items.AsReadOnly();

    public static BiddingAward Create(long requestId, string currency, DateTimeOffset atUtc,
        IReadOnlyCollection<BiddingAwardItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        if (requestId <= 0) throw new ArgumentOutOfRangeException(nameof(requestId));
        if (currency is null || currency.Length != 3 || !currency.All(char.IsAsciiLetterUpper))
            throw new ArgumentException("Currency must be a three-letter uppercase code.", nameof(currency));
        if (items.Count == 0 || items.Any(item => item is null || item.BiddingRequestId != requestId))
            throw new ArgumentException("Award items must belong to this request.", nameof(items));
        if (items.Select(item => item.BiddingRequestItemId).Distinct().Count() != items.Count)
            throw new ArgumentException("A request item can only be awarded once.", nameof(items));
        decimal total;
        try { total = items.Aggregate(0m, (sum, item) => checked(sum + item.LineTotal)); }
        catch (OverflowException) { throw new ArgumentOutOfRangeException(nameof(items), "Award total overflowed."); }
        BiddingOffer.ValidateMoney(total, nameof(items));
        var award = new BiddingAward
        {
            BiddingRequestId = requestId,
            Currency = currency,
            TotalAmount = total,
            AwardedAtUtc = atUtc.ToUniversalTime()
        };
        award._items.AddRange(items);
        return award;
    }
}
