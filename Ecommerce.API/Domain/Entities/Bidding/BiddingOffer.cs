namespace Ecommerce_Backend.Domain.Entities.Bidding;

public sealed class BiddingOffer
{
    public const decimal MaximumAmount = 9_999_999_999_999_999.99m;
    private readonly List<BiddingOfferItem> _items = [];

    private BiddingOffer() { }

    public long Id { get; private set; }
    public long BiddingRequestId { get; private set; }
    public int SupplierId { get; private set; }
    public BiddingOfferStatus Status { get; private set; }
    public decimal TotalAmount { get; private set; }
    public string Currency { get; private set; } = null!;
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }
    public byte[] RowVersion { get; private set; } = [];
    public IReadOnlyCollection<BiddingOfferItem> Items => _items.AsReadOnly();

    public static BiddingOffer Submit(int supplierId, long biddingRequestId, string currency,
        DateTimeOffset submittedAtUtc, IReadOnlyCollection<BiddingOfferItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        if (supplierId <= 0) throw new ArgumentOutOfRangeException(nameof(supplierId));
        if (biddingRequestId <= 0) throw new ArgumentOutOfRangeException(nameof(biddingRequestId));
        if (currency is null || currency.Length != 3 || !currency.All(char.IsAsciiLetterUpper))
            throw new ArgumentException("Supply a three-letter uppercase currency code.", nameof(currency));
        if (items.Count == 0) throw new ArgumentException("At least one offer item is required.", nameof(items));
        if (items.Any(item => item is null || item.BiddingRequestId != biddingRequestId))
            throw new ArgumentException("Every offer item must belong to this bidding request.", nameof(items));
        if (items.Select(item => item.BiddingRequestItemId).Distinct().Count() != items.Count)
            throw new ArgumentException("Request items must be unique within an offer.", nameof(items));

        decimal total;
        try
        {
            total = items.Aggregate(0m, (current, item) => checked(current + item.LineTotal));
        }
        catch (OverflowException)
        {
            throw new ArgumentOutOfRangeException(nameof(items), "The calculated offer total is too large.");
        }
        ValidateMoney(total, nameof(items));

        var timestamp = submittedAtUtc.ToUniversalTime();
        var offer = new BiddingOffer
        {
            SupplierId = supplierId,
            BiddingRequestId = biddingRequestId,
            Status = BiddingOfferStatus.Submitted,
            Currency = currency,
            TotalAmount = total,
            CreatedAtUtc = timestamp,
            UpdatedAtUtc = timestamp
        };
        offer._items.AddRange(items);
        return offer;
    }

    public void Revise(DateTimeOffset revisedAtUtc, IReadOnlyCollection<BiddingOfferItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        if (Status != BiddingOfferStatus.Submitted)
            throw new InvalidOperationException("Only a submitted offer can be revised.");
        if (items.Count == 0 || items.Any(item => item is null || item.BiddingRequestId != BiddingRequestId) ||
            items.Select(item => item.BiddingRequestItemId).Distinct().Count() != items.Count)
            throw new ArgumentException("The revised offer items are invalid.", nameof(items));

        decimal total;
        try
        {
            total = items.Aggregate(0m, (current, item) => checked(current + item.LineTotal));
        }
        catch (OverflowException)
        {
            throw new ArgumentOutOfRangeException(nameof(items), "The calculated offer total is too large.");
        }
        ValidateMoney(total, nameof(items));
        var existingItems = _items.ToDictionary(item => item.BiddingRequestItemId);
        var revisedItems = new List<BiddingOfferItem>(items.Count);
        foreach (var proposedItem in items)
        {
            if (existingItems.TryGetValue(proposedItem.BiddingRequestItemId, out var existingItem))
            {
                existingItem.ReviseUnitPrice(proposedItem.UnitPrice);
                revisedItems.Add(existingItem);
            }
            else
            {
                revisedItems.Add(proposedItem);
            }
        }
        _items.Clear();
        _items.AddRange(revisedItems);
        TotalAmount = total;
        UpdatedAtUtc = revisedAtUtc.ToUniversalTime();
    }

    public void Withdraw(DateTimeOffset withdrawnAtUtc)
    {
        if (Status != BiddingOfferStatus.Submitted)
            throw new InvalidOperationException("Only a submitted offer can be withdrawn.");
        Status = BiddingOfferStatus.Withdrawn;
        UpdatedAtUtc = withdrawnAtUtc.ToUniversalTime();
    }

    internal static void ValidateMoney(decimal amount, string parameterName)
    {
        if (amount <= 0 || amount > MaximumAmount || decimal.Round(amount, 2) != amount)
            throw new ArgumentOutOfRangeException(parameterName,
                "Amount must be positive, fit decimal(18,2), and have no more than two fractional digits.");
    }
}
