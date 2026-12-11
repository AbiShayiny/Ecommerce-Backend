using Ecommerce_Backend.Application.DTOs.Bidding;
using Ecommerce_Backend.Application.Validators.Bidding;
using Ecommerce_Backend.Domain.Entities.Bidding;

namespace Ecommerce_Backend.Application.Services.Implementations.Bidding;

internal static class SupplierBidPricing
{
    internal static (SupplierBidItem[] Items, decimal Total)? Calculate(IReadOnlyList<SupplierBidItemInput> offers)
    {
        var items = new SupplierBidItem[offers.Count];
        var budget = new BiddingBudgetAttribute();
        decimal total = 0;
        for (var index = 0; index < offers.Count; index++)
        {
            var offer = offers[index];
            if (offer.UnitPrice is not decimal price || !budget.IsValid(price) || offer.Quantity <= 0)
                return null;

            var lineTotal = price * offer.Quantity;
            if (lineTotal > BiddingRequest.MaximumBudget - total)
                return null;

            total += lineTotal;
            items[index] = new SupplierBidItem
            {
                BiddingRequestItemId = offer.BiddingRequestItemId,
                ProductId = offer.ProductId,
                Quantity = offer.Quantity,
                UnitPrice = price,
                LineTotal = lineTotal,
                WarrantyMonths = offer.WarrantyMonths,
                DeliveryDays = offer.DeliveryDays,
                Specifications = offer.Specifications?.Trim(),
                Terms = offer.Terms?.Trim()
            };
        }

        return (items, total);
    }
}
