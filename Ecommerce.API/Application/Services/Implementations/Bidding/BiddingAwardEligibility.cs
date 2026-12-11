using Ecommerce_Backend.Application.DTOs.Bidding;
using Ecommerce_Backend.Application.Repositories.Interfaces.Bidding;
using Ecommerce_Backend.Application.Validators.Bidding;
using Ecommerce_Backend.Domain.Entities.Bidding;
using static Ecommerce_Backend.Application.DTOs.Bidding.BiddingAwardEligibilityReason;

namespace Ecommerce_Backend.Application.Services.Implementations.Bidding;

internal static class BiddingAwardEligibility
{
    private static readonly BiddingBudgetAttribute PriceRule = new();

    internal static bool IsWindowOpen(BiddingRequest request, DateTimeOffset? awardDeadline, DateTimeOffset now) =>
        request.StatusAt(now) == BiddingRequestStatus.Closed && request.EndAtUtc <= now && now < awardDeadline;

    internal static BiddingAwardEligibleQuotation Evaluate(AwardQuotationRow quotation,
        IReadOnlyDictionary<long, BiddingComparisonRequirement> requirements)
    {
        var repeatedItems = quotation.Items.GroupBy(item => item.RequestItemId)
            .Where(group => group.Count() > 1).Select(group => group.Key).ToHashSet();
        var items = quotation.Items.Select(item => EvaluateItem(quotation, item,
            requirements.GetValueOrDefault(item.RequestItemId), repeatedItems.Contains(item.RequestItemId))).ToArray();
        var covered = items.Count(item => !item.ReasonCodes.Contains(InvalidQuotationItem));
        var eligible = items.Count(item => item.IsEligible);
        var complete = requirements.Count > 0 && covered == requirements.Count;

        var aggregateShortage = quotation.Items.Where(item => item.Quantity > 0 && item.ProductOwnerId == quotation.SupplierId)
            .GroupBy(item => item.ProductId)
            .Any(group => group.Count() > 1 && group.All(item => item.AvailableStock >= item.Quantity) &&
                group.Sum(item => (long)item.Quantity) > group.First().AvailableStock);
        var stockFeasible = items.Length > 0 && covered == items.Length && !aggregateShortage &&
            quotation.Items.All(item => item.ProductOwnerId == quotation.SupplierId && item.AvailableStock >= item.Quantity);

        var reasons = items.SelectMany(item => item.ReasonCodes).ToHashSet();
        if (!quotation.SupplierAvailable)
            reasons.Add(SupplierUnavailable);
        if (items.Length == 0)
            reasons.Add(InvalidQuotationItem);
        if (aggregateShortage)
            reasons.Add(AggregateStockInsufficient);
        if (!PriceRule.IsValid(quotation.TotalAmount) || quotation.TotalAmount != items.Sum(item => item.NegotiatedLineTotal))
            reasons.Add(InvalidNegotiatedPrice);

        return new(quotation.Id, quotation.BusinessName, quotation.RevisionNumber, quotation.RowVersion,
            quotation.TotalAmount, requirements.Count, covered, eligible, Coverage(covered, requirements.Count),
            Coverage(eligible, requirements.Count), complete, stockFeasible,
            complete && stockFeasible && reasons.Count == 0, items, reasons.Order().ToArray());
    }

    private static BiddingAwardEligibleItem EvaluateItem(AwardQuotationRow quotation, AwardQuotationLineRow item,
        BiddingComparisonRequirement? requirement, bool duplicate)
    {
        var reasons = new List<BiddingAwardEligibilityReason>();
        if (!quotation.SupplierAvailable)
            reasons.Add(SupplierUnavailable);
        if (requirement is null || duplicate || item.Quantity <= 0 || item.Quantity != requirement.Quantity)
            reasons.Add(InvalidQuotationItem);
        if (!PriceRule.IsValid(item.UnitPrice) || !PriceRule.IsValid(item.LineTotal) ||
            item.LineTotal != item.UnitPrice * item.Quantity)
            reasons.Add(InvalidNegotiatedPrice);

        var productAvailable = false;
        if (item.ProductOwnerId is not null && item.ProductOwnerId != quotation.SupplierId)
            reasons.Add(ProductOwnershipMismatch);
        else if (!item.InBiddingCatalogue || item.ProductCategoryId != requirement?.CategoryId)
            reasons.Add(ProductUnavailable);
        else
        {
            productAvailable = true;
            if (item.AvailableStock < item.Quantity || item.AvailableStock is null)
                reasons.Add(InsufficientStock);
        }

        return new(item.RequestItemId, item.Id, item.ProductId,
            productAvailable && quotation.SupplierAvailable ? item.ProductName : null,
            requirement?.Quantity, item.Quantity, item.UnitPrice, item.LineTotal, item.WarrantyMonths,
            item.DeliveryDays, reasons.Count == 0, reasons);
    }

    private static decimal Coverage(int covered, int requested) =>
        requested == 0 ? 0 : Math.Round(100m * covered / requested, 2);
}
