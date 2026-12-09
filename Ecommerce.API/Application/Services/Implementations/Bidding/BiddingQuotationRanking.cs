using Ecommerce_Backend.Application.DTOs.Bidding;
using Ecommerce_Backend.Application.Repositories.Interfaces.Bidding;
using Ecommerce_Backend.Domain.Entities.Bidding;

namespace Ecommerce_Backend.Application.Services.Implementations.Bidding;

internal sealed class BiddingQuotationRanking(
    IReadOnlyList<BiddingComparisonRequirement> requirements,
    BiddingRankingQuery query,
    long? feedbackBidId = null)
{
    internal const string Algorithm = "weighted-quotation-v1";
    private const int ScorePrecision = 6;
    private const string InsufficientFeedback = "Insufficient comparison data.";
    private const string AvailableFeedback = "Anonymous comparison is available.";
    private enum Pass { Observe, Rank, SetCaller, CompareCaller }
    private static readonly BiddingRankingExplanation Explanation = new(
        "Lowest negotiated total divided by the offer total, times 100. For a request item the quantities are equal.",
        "Offered warranty divided by the highest warranty, times 100. An all-zero set receives 100.",
        "Fastest positive delivery time divided by the offered delivery time, times 100.",
        "Complete baskets use the sum of negotiated line totals, the mean warranty across request items and the slowest delivery.",
        "Weighted scores are published to six decimal places. Equal published scores share a competition rank, ordered by quotation ID.",
        "Current active submitted offers for the full requested quantity. Current stock and supplier fulfilment eligibility are not checked.");

    private readonly Dictionary<long, RankingSet> _items = requirements.ToDictionary(item => item.Id, _ => new RankingSet());
    private readonly Dictionary<long, int> _quantities = requirements.ToDictionary(item => item.Id, item => item.Quantity);
    private readonly RankingSet _baskets = new();
    private int _totalActiveQuotations;
    private ComparisonQuotationRow? _caller;

    public void Observe(ComparisonQuotationRow quote)
    {
        _totalActiveQuotations++;
        if (quote.Id == feedbackBidId)
            _caller = quote;
        Process(quote, Pass.Observe);
    }

    public void Score(ComparisonQuotationRow quote) => Process(quote, Pass.Rank);

    public bool PrepareFeedback()
    {
        if (_caller is not null)
            Process(_caller, Pass.SetCaller);

        return _baskets.CanDisclose || _items.Values.Any(set => set.CanDisclose);
    }

    public void CompareForFeedback(ComparisonQuotationRow quote) => Process(quote, Pass.CompareCaller);

    private void Process(ComparisonQuotationRow quote, Pass pass)
    {
        var offers = quote.Items.Where(offer =>
            _quantities.TryGetValue(offer.BiddingRequestItemId, out var quantity) && offer.Quantity == quantity &&
            offer.UnitPrice > 0 && offer.LineTotal > 0 && offer.WarrantyMonths >= 0 && offer.DeliveryDays > 0).ToArray();
        if (offers.Length == 0)
            return;

        // SupplierBidItems has a unique key for each quotation and request item.
        var coverage = Math.Round(100m * offers.Length / requirements.Count, 2);
        foreach (var offer in offers)
        {
            Add(_items[offer.BiddingRequestItemId], quote, offer, offer.LineTotal,
                offer.WarrantyMonths, offer.DeliveryDays, coverage, pass);
        }

        if (offers.Length == requirements.Count)
        {
            Add(_baskets, quote, null, offers.Sum(offer => offer.LineTotal),
                offers.Average(offer => (decimal)offer.WarrantyMonths), offers.Max(offer => offer.DeliveryDays),
                coverage, pass);
        }
    }

    private void Add(RankingSet set, ComparisonQuotationRow quote, BiddingComparisonOffer? offer,
        decimal total, decimal warranty, int delivery, decimal coverage, Pass pass)
    {
        if (pass == Pass.Observe)
        {
            set.Observe(total, warranty, delivery);
            return;
        }

        if (pass == Pass.CompareCaller && !set.CanDisclose)
            return;

        var (criteria, score) = ScoreOffer(total, warranty, delivery, set.LowestTotal,
            set.HighestWarranty, set.FastestDelivery, query);
        var entry = new BiddingRankedQuotation(0, quote.Id, quote.SupplierBusinessName, quote.RevisionNumber,
            offer?.ProductId, offer?.ProductName, offer?.UnitPrice, total, Round(warranty), delivery, coverage,
            criteria, score);
        switch (pass)
        {
            case Pass.SetCaller:
                set.Caller = entry;
                break;
            case Pass.CompareCaller:
                set.CompareWithCaller(entry);
                break;
            case Pass.Rank:
                set.Keep(entry, query.ResultLimit);
                break;
        }
    }

    public BiddingRankingResponse ToResponse(long requestId, BiddingRequestStatus status)
    {
        var ranks = _items.Values.Any(set => set.Count > 0)
            ? requirements.Select(item => new BiddingItemRanking(item.Id, item.ProductName, item.Quantity,
                _items[item.Id].Count, _items[item.Id].Results())).ToArray()
            : [];
        return new(requestId, status, EffectiveWeights(query), Algorithm, _totalActiveQuotations,
            query.ResultLimit, Explanation, ranks, _baskets.Count, _baskets.Results());
    }

    public SupplierRankingFeedbackResponse ToSupplierFeedback(SupplierBid bid)
    {
        var items = requirements.Where(item => _items[item.Id].Caller is not null)
            .Select(item =>
            {
                var set = _items[item.Id];
                var own = set.Caller!;
                return new SupplierRankingItemFeedback(item.Id, own.OfferedProductId!.Value, own.OfferedProductName!,
                    item.Quantity, own.NegotiatedUnitPrice!.Value, own.NegotiatedTotal, (int)own.WarrantyMonths,
                    own.DeliveryDays, set.Feedback());
            }).ToArray();
        var basket = _baskets.Caller is null ? null : _baskets.Feedback();
        var available = basket?.FeedbackAvailable == true || items.Any(item => item.Feedback.FeedbackAvailable);
        var coverage = items.Length == 0 ? 0m : _items[items[0].BiddingRequestItemId].Caller!.BasketCoveragePercentage;
        return new(bid.Id, bid.BiddingRequestId, bid.CurrentRevisionNumber, BiddingRequestStatus.Open, bid.Status,
            Algorithm, EffectiveWeights(query), bid.TotalAmount, coverage,
            available, available ? AvailableFeedback : InsufficientFeedback, items, basket, available
                ? ["Review whether the negotiated price can be reduced.", "Check whether a longer warranty or earlier delivery is feasible."]
                : [],
            "Feedback is available while bidding is open. Bands use fixed platform weights and require at least three comparable active offers per item or complete basket. Bands can change as offers change.");
    }

    internal static (BiddingRankingFactors Factors, decimal Score) ScoreOffer(decimal total, decimal warranty,
        int delivery, decimal lowestTotal, decimal highestWarranty, int fastestDelivery, BiddingRankingPreferences query)
    {
        var priceScore = 100m * (lowestTotal / total);
        var warrantyScore = highestWarranty == 0 ? 100m : 100m * (warranty / highestWarranty);
        var deliveryScore = 100m * ((decimal)fastestDelivery / delivery);
        var weightSum = query.PriceWeight + query.WarrantyWeight + query.DeliveryWeight;
        var score = (priceScore * query.PriceWeight + warrantyScore * query.WarrantyWeight +
            deliveryScore * query.DeliveryWeight) / weightSum;
        return (new(Round(priceScore), Round(warrantyScore), Round(deliveryScore)), Round(score));
    }

    internal static BiddingRankingFactors EffectiveWeights(BiddingRankingPreferences query)
    {
        var sum = query.PriceWeight + query.WarrantyWeight + query.DeliveryWeight;
        var price = Round(100m * (query.PriceWeight / sum));
        var warranty = Round(100m * (query.WarrantyWeight / sum));
        var delivery = Round(100m * (query.DeliveryWeight / sum));
        // Apply the display rounding remainder to the largest weight, preserving zero-weight criteria.
        var remainder = 100m - price - warranty - delivery;
        if (query.PriceWeight >= query.WarrantyWeight && query.PriceWeight >= query.DeliveryWeight)
            price += remainder;
        else if (query.WarrantyWeight >= query.DeliveryWeight)
            warranty += remainder;
        else
            delivery += remainder;
        return new(price, warranty, delivery);
    }

    private static decimal Round(decimal value) => Math.Round(value, ScorePrecision, MidpointRounding.AwayFromZero);

    private sealed class RankingSet
    {
        private const int MinimumFeedbackCohort = 3;
        private static readonly IComparer<BiddingRankedQuotation> RankingOrder =
            Comparer<BiddingRankedQuotation>.Create((left, right) =>
            {
                var scoreOrder = right.WeightedScore.CompareTo(left.WeightedScore);
                return scoreOrder != 0 ? scoreOrder : left.SupplierBidId.CompareTo(right.SupplierBidId);
            });

        private readonly List<BiddingRankedQuotation> _leaders = [];
        private int _aheadOverall;
        private int _aheadPrice;
        private int _aheadWarranty;
        private int _aheadDelivery;
        public BiddingRankedQuotation? Caller { get; set; }
        public bool CanDisclose => Caller is not null && Count >= MinimumFeedbackCohort;
        public int Count { get; private set; }
        public decimal LowestTotal { get; private set; } = decimal.MaxValue;
        public decimal HighestWarranty { get; private set; }
        public int FastestDelivery { get; private set; } = int.MaxValue;

        public void Observe(decimal price, decimal warranty, int delivery)
        {
            Count++;
            LowestTotal = Math.Min(LowestTotal, price);
            HighestWarranty = Math.Max(HighestWarranty, warranty);
            FastestDelivery = Math.Min(FastestDelivery, delivery);
        }

        public void Keep(BiddingRankedQuotation offer, int limit)
        {
            var index = _leaders.BinarySearch(offer, RankingOrder);
            if (index < 0)
                index = ~index;
            if (index >= limit)
                return;

            _leaders.Insert(index, offer);
            if (_leaders.Count > limit)
                _leaders.RemoveAt(limit);
        }

        public void CompareWithCaller(BiddingRankedQuotation offer)
        {
            var caller = Caller!;
            if (offer.WeightedScore > caller.WeightedScore)
                _aheadOverall++;
            if (offer.CriterionScores.Price > caller.CriterionScores.Price)
                _aheadPrice++;
            if (offer.CriterionScores.Warranty > caller.CriterionScores.Warranty)
                _aheadWarranty++;
            if (offer.CriterionScores.Delivery > caller.CriterionScores.Delivery)
                _aheadDelivery++;
        }

        public SupplierRankingFeedback Feedback()
        {
            if (!CanDisclose)
                return new(false, InsufficientFeedback, null);

            var cohortBand = Count < 10 ? "3-9" : Count < 25 ? "10-24" : "25+";
            return new(true, AvailableFeedback,
                new(Band(_aheadOverall), cohortBand, Band(_aheadPrice), Band(_aheadWarranty), Band(_aheadDelivery)));
        }

        // Count strictly better offers so tied positions follow the buyer's competition ranks.
        private string Band(int ahead) => (3L * ahead / Count) switch
        {
            0 => "upper-third",
            1 => "middle-third",
            _ => "lower-third"
        };

        public IReadOnlyList<BiddingRankedQuotation> Results()
        {
            var results = new BiddingRankedQuotation[_leaders.Count];
            var rank = 0;
            for (var index = 0; index < results.Length; index++)
            {
                if (index == 0 || _leaders[index].WeightedScore != _leaders[index - 1].WeightedScore)
                    rank = index + 1;
                results[index] = _leaders[index] with { Rank = rank };
            }
            return results;
        }
    }
}
