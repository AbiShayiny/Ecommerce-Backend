using System.Text.Json.Serialization;

namespace Ecommerce_Backend.Domain.Entities.Bidding;

[JsonConverter(typeof(JsonStringEnumConverter<SupplierBidStatus>))]
public enum SupplierBidStatus { Active = 0, Withdrawn = 1 }

public sealed class SupplierBid
{
    public const int TermsLimit = 2000;
    public const int ReasonLimit = 500;
    public const int MaximumDeliveryDays = 365;
    private SupplierBid() { }

    internal SupplierBid(long requestId, int supplierId, DateTimeOffset now)
    {
        BiddingRequestId = requestId;
        SupplierId = supplierId;
        CreatedAtUtc = UpdatedAtUtc = now;
    }

    public long Id { get; private set; }
    public long BiddingRequestId { get; private set; }
    public BiddingRequest Request { get; private set; } = null!;
    public int SupplierId { get; private set; }
    public SupplierBidStatus Status { get; private set; }
    public decimal TotalAmount { get; private set; }
    public string? Terms { get; private set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }
    public DateTimeOffset? WithdrawnAtUtc { get; private set; }
    public string? WithdrawalReason { get; private set; }
    public int CurrentRevisionNumber { get; private set; }
    public byte[] RowVersion { get; private set; } = [];
    public ICollection<SupplierBidItem> Items { get; } = new List<SupplierBidItem>();
    public ICollection<BidRevision> Revisions { get; } = new List<BidRevision>();

    internal void ReplaceQuote(decimal total, string? terms, IReadOnlyList<SupplierBidItem> items,
        string snapshot, string? reason, DateTimeOffset now)
    {
        TotalAmount = total;
        Terms = terms;
        UpdatedAtUtc = now;
        Items.Clear();
        foreach (var item in items)
            Items.Add(item);
        CurrentRevisionNumber = checked(CurrentRevisionNumber + 1);
        Revisions.Add(new BidRevision(CurrentRevisionNumber, now, snapshot, reason));
    }

    internal void Withdraw(string reason, DateTimeOffset now)
    {
        Status = SupplierBidStatus.Withdrawn;
        WithdrawnAtUtc = UpdatedAtUtc = now;
        WithdrawalReason = reason;
    }
}
