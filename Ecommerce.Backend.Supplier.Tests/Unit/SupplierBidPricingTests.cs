using System.ComponentModel.DataAnnotations;
using Ecommerce_Backend.Application.DTOs.Bidding;
using Ecommerce_Backend.Application.Services.Implementations.Bidding;
using Ecommerce_Backend.Domain.Entities.Bidding;
using Xunit;

namespace Ecommerce.Backend.Supplier.Tests.Unit;

public sealed class SupplierBidPricingTests
{
    [Fact]
    public void NegotiatedPricesAreMultipliedExactlyAndAdded()
    {
        var quote = SupplierBidPricing.Calculate([Offer(3, 10.11m), Offer(2, 5.05m)])!.Value;
        Assert.Equal(40.43m, quote.Total);
        Assert.Equal(new[] { 30.33m, 10.10m }, quote.Items.Select(item => item.LineTotal));
    }

    [Fact]
    public void RejectsLineAndBasketOverflowWithoutRounding()
    {
        Assert.NotNull(SupplierBidPricing.Calculate([Offer(1, BiddingRequest.MaximumBudget)]));
        Assert.Null(SupplierBidPricing.Calculate([Offer(int.MaxValue, BiddingRequest.MaximumBudget)]));
        Assert.Null(SupplierBidPricing.Calculate([Offer(1, BiddingRequest.MaximumBudget), Offer(1, 0.01m)]));
        Assert.Null(SupplierBidPricing.Calculate([Offer(1, 1.001m)]));
        Assert.Null(SupplierBidPricing.Calculate([Offer(0, 1m)]));
    }

    [Fact]
    public void RejectsDuplicateRequestItems()
    {
        var bid = new SaveSupplierBid { Items = [Offer(1, 10), Offer(1, 15)] };
        Assert.Single(bid.Validate(new ValidationContext(bid)));
    }

    private static SupplierBidItemInput Offer(int quantity, decimal unitPrice) =>
        new() { BiddingRequestItemId = 1, ProductId = 1, Quantity = quantity, UnitPrice = unitPrice, DeliveryDays = 1 };
}
