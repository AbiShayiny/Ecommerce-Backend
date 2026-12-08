using System.ComponentModel.DataAnnotations;
using Ecommerce_Backend.Application.DTOs.Bidding;
using Ecommerce_Backend.Domain.Entities.Bidding;
using Ecommerce_Backend.Domain.Entities.Order;
using Ecommerce_Backend.Domain.Enums.Payment;
using Xunit;

namespace Ecommerce.Backend.Supplier.Tests.Unit;

public sealed class BiddingOfferTests
{
    [Fact]
    public void OfferCalculatesLineAndTotalAmountsAndNormalizesUtc()
    {
        var submittedAt = new DateTimeOffset(2026, 12, 8, 12, 30, 0, TimeSpan.FromHours(5.5));
        var first = BiddingOfferItem.Create(51, 101, 3, 12.35m);
        var second = BiddingOfferItem.Create(51, 102, 2, 7.40m);

        var offer = BiddingOffer.Submit(8, 51, "LKR", submittedAt, [first, second]);

        Assert.Equal(37.05m, first.LineTotal);
        Assert.Equal(14.80m, second.LineTotal);
        Assert.Equal(51.85m, offer.TotalAmount);
        Assert.Equal(TimeSpan.Zero, offer.CreatedAtUtc.Offset);
        Assert.Equal(offer.CreatedAtUtc, offer.UpdatedAtUtc);
        Assert.Equal(BiddingOfferStatus.Submitted, offer.Status);
        Assert.Equal("LKR", offer.Currency);
    }

    [Fact]
    public void OfferRejectsItemsFromAnotherRequestAndDuplicateRequestItems()
    {
        var wrongRequest = BiddingOfferItem.Create(52, 101, 1, 5m);
        Assert.Throws<ArgumentException>(() =>
            BiddingOffer.Submit(8, 51, "LKR", DateTimeOffset.UtcNow, [wrongRequest]));

        var first = BiddingOfferItem.Create(51, 101, 1, 5m);
        var duplicate = BiddingOfferItem.Create(51, 101, 2, 7m);
        Assert.Throws<ArgumentException>(() =>
            BiddingOffer.Submit(8, 51, "LKR", DateTimeOffset.UtcNow, [first, duplicate]));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void OfferItemRejectsNonpositiveQuantity(int quantity) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => BiddingOfferItem.Create(51, 101, quantity, 1m));

    [Fact]
    public void OfferItemRejectsInvalidPriceScaleAndOverflow()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => BiddingOfferItem.Create(51, 101, 1, 1.001m));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            BiddingOfferItem.Create(51, 101, 2, BiddingOffer.MaximumAmount));
    }

    [Fact]
    public void OfferRejectsInvalidCurrencyAndEmptyLineSet()
    {
        var line = BiddingOfferItem.Create(51, 101, 1, 5m);
        Assert.Throws<ArgumentException>(() => BiddingOffer.Submit(8, 51, "lkr", DateTimeOffset.UtcNow, [line]));
        Assert.Throws<ArgumentException>(() => BiddingOffer.Submit(8, 51, "LKR", DateTimeOffset.UtcNow, []));
    }

    [Fact]
    public void RequestValidationRejectsDuplicateItemsInvalidPriceAndClientQuantity()
    {
        var duplicate = new SubmitBiddingOfferRequest
        {
            Items = [Line(101, 1m), Line(101, 2m)]
        };
        Assert.NotEmpty(Validate(duplicate));

        var invalidPrice = new SubmitBiddingOfferRequest { Items = [Line(101, 0m)] };
        Assert.NotEmpty(Validate(invalidPrice));

        Assert.Throws<System.Text.Json.JsonException>(() => System.Text.Json.JsonSerializer.Deserialize<SubmitBiddingOfferRequest>(
            """{"items":[{"biddingRequestItemId":101,"unitPrice":1.25,"quantity":2}]}""",
            new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web)));
    }

    [Fact]
    public void RevisionRecalculatesServerTotalsAndPreservesCurrencyAndSubmissionTime()
    {
        var submittedAt = DateTimeOffset.UtcNow.AddMinutes(-10);
        var offer = BiddingOffer.Submit(8, 51, "LKR", submittedAt,
            [BiddingOfferItem.Create(51, 101, 3, 10m)]);
        var revisedAt = submittedAt.AddMinutes(5);
        offer.Revise(revisedAt,
            [BiddingOfferItem.Create(51, 102, 2, 12.50m), BiddingOfferItem.Create(51, 103, 1, 5m)]);

        Assert.Equal(30m, offer.TotalAmount);
        Assert.Equal("LKR", offer.Currency);
        Assert.Equal(submittedAt.ToUniversalTime(), offer.CreatedAtUtc);
        Assert.Equal(revisedAt.ToUniversalTime(), offer.UpdatedAtUtc);
        Assert.Equal(new long[] { 102, 103 }, offer.Items.Select(item => item.BiddingRequestItemId).ToArray());
        Assert.All(offer.Items, item => Assert.True(item.Quantity > 0));
    }

    [Fact]
    public void WithdrawalIsTerminalAndRetainsOfferItemsAndTotals()
    {
        var submittedAt = DateTimeOffset.UtcNow.AddMinutes(-10);
        var offer = BiddingOffer.Submit(8, 51, "LKR", submittedAt,
            [BiddingOfferItem.Create(51, 101, 3, 10m)]);
        var withdrawnAt = submittedAt.AddMinutes(5);
        offer.Withdraw(withdrawnAt);

        Assert.Equal(BiddingOfferStatus.Withdrawn, offer.Status);
        Assert.Equal(30m, offer.TotalAmount);
        Assert.Single(offer.Items);
        Assert.Equal(withdrawnAt.ToUniversalTime(), offer.UpdatedAtUtc);
        Assert.Throws<InvalidOperationException>(() => offer.Withdraw(withdrawnAt.AddMinutes(1)));
        Assert.Throws<InvalidOperationException>(() => offer.Revise(withdrawnAt.AddMinutes(1),
            [BiddingOfferItem.Create(51, 101, 3, 8m)]));
    }

    [Theory]
    [InlineData(0, 20)]
    [InlineData(1, 0)]
    [InlineData(1, 101)]
    [InlineData(100001, 20)]
    public void BuyerOfferPaginationRejectsValuesOutsideTheDocumentedRange(int page, int pageSize)
    {
        var query = new BuyerBiddingOffersQuery { Page = page, PageSize = pageSize };
        var results = new List<ValidationResult>();
        Validator.TryValidateObject(query, new ValidationContext(query), results, validateAllProperties: true);
        Assert.NotEmpty(results);
    }

    [Fact]
    public void EffectiveBiddingStatusUsesUtcDeadlineBoundaryForBuyerVisibilityGate()
    {
        var now = DateTimeOffset.UtcNow;
        Assert.Equal(BiddingRequestStatus.Closed, BiddingRequest.EffectiveStatusAt(
            BiddingRequestStatus.Open, now.AddHours(-1), now, now));
        Assert.Equal(BiddingRequestStatus.Open, BiddingRequest.EffectiveStatusAt(
            BiddingRequestStatus.Open, now.AddHours(-1), now.AddTicks(1), now));
        Assert.Equal(BiddingRequestStatus.Cancelled, BiddingRequest.EffectiveStatusAt(
            BiddingRequestStatus.Cancelled, now.AddHours(-1), now.AddHours(1), now));
    }

    [Fact]
    public void RequestExtensionAdvancesUtcDeadlineAndAccumulatesExtensionTracking()
    {
        var now = DateTimeOffset.UtcNow;
        var request = new BiddingRequest(5, now);
        request.Publish(12, 60, now.AddMinutes(-1), now.AddMinutes(59), now);
        var newEnd = request.ExtendDeadline(30, now.AddMinutes(1));
        var history = BiddingRequestExtension.Create(1, request.ExtensionCount,
            30, now.AddMinutes(59), newEnd, now.AddMinutes(1));

        Assert.Equal(now.AddMinutes(89), newEnd);
        Assert.Equal(1, request.ExtensionCount);
        Assert.Equal(30, request.TotalExtensionMinutes);
        Assert.Equal(1, history.ExtensionNumber);
        Assert.Equal(now.AddMinutes(59), history.PreviousEndAtUtc);
        Assert.Equal(newEnd, history.NewEndAtUtc);
    }

    [Fact]
    public void AwardSnapshotsSelectedOfferLinesAndCalculatesImmutableTotal()
    {
        var first = BiddingAwardItem.Snapshot(51, 101, 801, 91, 3, 10m, 30m);
        var second = BiddingAwardItem.Snapshot(51, 102, 802, 92, 5, 8m, 40m);
        var now = new DateTimeOffset(2026, 12, 8, 12, 30, 0, TimeSpan.FromHours(5.5));

        var award = BiddingAward.Create(51, "LKR", now, [first, second]);

        Assert.Equal(70m, award.TotalAmount);
        Assert.Equal(now.ToUniversalTime(), award.AwardedAtUtc);
        Assert.Equal(new long[] { 101, 102 }, award.Items.Select(x => x.BiddingRequestItemId).ToArray());
        Assert.Throws<ArgumentException>(() => BiddingAward.Create(51, "LKR", now, [first,
            BiddingAwardItem.Snapshot(51, 101, 803, 91, 3, 9m, 27m)]));
        Assert.Throws<ArgumentException>(() => BiddingAward.Create(51, "LKR", now,
            [BiddingAwardItem.Snapshot(52, 103, 804, 91, 1, 1m, 1m)]));
        Assert.Throws<ArgumentException>(() => BiddingAwardItem.Snapshot(51, 103, 804, 91, 1, 2m, 1m));
    }

    [Fact]
    public void BiddingOrderSnapshotsAwardAmountsAndCreatesAnUnpaidPickupOrderWithoutProductItems()
    {
        var awardItem = BiddingAwardItem.Snapshot(51, 101, 801, 91, 3, 10m, 30m);
        var award = BiddingAward.Create(51, "LKR", DateTimeOffset.UtcNow, [awardItem]);
        // Conversion snapshots an award and award item after EF assigns their database identities.
        typeof(BiddingAward).GetProperty(nameof(BiddingAward.Id))!.SetValue(award, 701L);
        typeof(BiddingAwardItem).GetProperty(nameof(BiddingAwardItem.Id))!.SetValue(awardItem, 702L);
        typeof(BiddingAwardItem).GetProperty(nameof(BiddingAwardItem.BiddingAwardId))!.SetValue(awardItem, award.Id);
        var line = BiddingOrderItem.Snapshot(award.Items.Single());
        var buyerId = Guid.NewGuid();
        var createdAt = DateTimeOffset.UtcNow;
        var pickup = new OrderPickupSnapshot("Approved collection location", "Colombo", null);

        var order = Order.FromBiddingAward(buyerId, 91, award.Id, award.Currency,
            PaymentMethod.PayOnCollection, [line], pickup, createdAt);

        Assert.Equal(buyerId, order.BuyerUserId);
        Assert.Equal(91, order.SupplierId);
        Assert.Equal(award.Id, order.BiddingAwardId);
        Assert.Equal(30m, order.Total);
        Assert.Equal("LKR", order.Currency);
        Assert.Equal(PaymentMethod.PayOnCollection, order.PaymentMethod);
        Assert.Equal(PaymentStatus.Unpaid, order.Payment!.Status);
        Assert.True(order.IsPickupEnrolled);
        Assert.Empty(order.Items);
        Assert.Single(order.BiddingItems);
        Assert.Equal(30m, order.BiddingItems.Single().LineTotal);
    }

    private static SubmitBiddingOfferItemRequest Line(long id, decimal unitPrice) => new()
    {
        BiddingRequestItemId = id,
        UnitPrice = unitPrice
    };

    private static List<ValidationResult> Validate(SubmitBiddingOfferRequest request)
    {
        var results = new List<ValidationResult>();
        Validator.TryValidateObject(request, new ValidationContext(request), results, validateAllProperties: true);
        return results;
    }
}
