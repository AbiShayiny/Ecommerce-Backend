using Ecommerce_Backend.Application.DTOs.Bidding;
using Ecommerce_Backend.Application.Repositories.Interfaces.Bidding;

namespace Ecommerce_Backend.Application.Services.Implementations.Bidding;

internal sealed record SplitBasketCandidate(int SupplierId, int AvailableStock, BiddingSplitBasketAllocation Allocation)
{
    public decimal Cost => Allocation.NegotiatedLineTotal;
    public decimal Score => Allocation.WeightedScore ?? 0m;
}

internal sealed class BiddingSplitBasketCandidates(IReadOnlyList<BiddingComparisonRequirement> requirements,
    int limit = BiddingSplitBasketCandidates.DefaultLimit)
{
    internal const int DefaultLimit = 10_000;
    private readonly Dictionary<long, ScoringBaseline> _baselines = requirements.ToDictionary(item => item.Id, _ => new ScoringBaseline());
    private readonly List<SplitBasketCandidate> _retained = [];
    private SplitBasketCandidate[]? _singleSupplier;
    private decimal _singleSupplierTotal;
    public long EligibleCount { get; private set; }
    public bool HasActiveQuotations { get; private set; }
    public bool LimitReached => EligibleCount > _retained.Count;
    public int Limit => limit;
    public int RetainedCount => _retained.Count;
    public long[] MissingItemIds => requirements.Where(item => !_baselines[item.Id].HasOffer).Select(item => item.Id).ToArray();

    public void Observe(AwardQuotationRow raw, BiddingAwardEligibleQuotation eligibility)
    {
        HasActiveQuotations = true;
        var keepSingle = eligibility.IsCompleteBasketEligible && (_singleSupplier is null ||
            eligibility.NegotiatedTotal < _singleSupplierTotal ||
            (eligibility.NegotiatedTotal == _singleSupplierTotal && raw.Id < _singleSupplier[0].Allocation.SupplierBidId));
        var single = keepSingle ? new List<SplitBasketCandidate>(requirements.Count) : null;
        // Evaluate preserves the projection's line order.
        for (var index = 0; index < eligibility.Items.Count; index++)
        {
            var item = eligibility.Items[index];
            if (!item.IsEligible)
                continue;

            EligibleCount++;
            _baselines[item.BiddingRequestItemId].Observe(item);
            if (_retained.Count == limit && single is null)
                continue;

            var candidate = new SplitBasketCandidate(raw.SupplierId, raw.Items[index].AvailableStock!.Value,
                new(item.BiddingRequestItemId, raw.Id, item.SupplierBidItemId, raw.RevisionNumber, raw.RowVersion,
                    raw.BusinessName, item.OfferedProductId, item.ProductName!, item.OfferedQuantity,
                    item.NegotiatedUnitPrice, item.NegotiatedLineTotal, item.WarrantyMonths, item.DeliveryDays, null));
            if (_retained.Count < limit)
                _retained.Add(candidate);
            single?.Add(candidate);
        }

        if (single is not null)
        {
            _singleSupplier = single.ToArray();
            _singleSupplierTotal = eligibility.NegotiatedTotal;
        }
    }

    public SplitBasketCandidate[] ScoreRetained(BiddingRankingPreferences preferences) =>
        _retained.Select(candidate => Score(candidate, preferences)).ToArray();

    public SplitBasketCandidate[]? ScoreSingleSupplier(BiddingRankingPreferences preferences) =>
        _singleSupplier?.Select(candidate => Score(candidate, preferences)).ToArray();

    private SplitBasketCandidate Score(SplitBasketCandidate candidate, BiddingRankingPreferences preferences)
    {
        var item = candidate.Allocation;
        var baseline = _baselines[item.BiddingRequestItemId];
        var (_, score) = BiddingQuotationRanking.ScoreOffer(candidate.Cost, item.WarrantyMonths, item.DeliveryDays,
            baseline.Lowest, baseline.LongestWarranty, baseline.FastestDelivery, preferences);
        return candidate with { Allocation = item with { WeightedScore = score } };
    }

    private sealed class ScoringBaseline
    {
        public bool HasOffer { get; private set; }
        public decimal Lowest { get; private set; } = decimal.MaxValue;
        public int LongestWarranty { get; private set; }
        public int FastestDelivery { get; private set; } = int.MaxValue;

        public void Observe(BiddingAwardEligibleItem offer)
        {
            HasOffer = true;
            Lowest = Math.Min(Lowest, offer.NegotiatedLineTotal);
            LongestWarranty = Math.Max(LongestWarranty, offer.WarrantyMonths);
            FastestDelivery = Math.Min(FastestDelivery, offer.DeliveryDays);
        }
    }
}
