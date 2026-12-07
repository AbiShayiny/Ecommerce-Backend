using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Ecommerce_Backend.Application.DTOs.Bidding;
using Ecommerce_Backend.Application.Validators.Bidding;
using Ecommerce_Backend.Domain.Entities.Bidding;
using Xunit;

namespace Ecommerce.Backend.Supplier.Tests.Unit;

public sealed class BiddingRequestTests
{
    [Fact]
    public void ScheduledAndOpenStatusesRespectHalfOpenTimeWindow()
    {
        var now = new DateTimeOffset(2026, 12, 7, 8, 0, 0, TimeSpan.Zero);
        var request = new BiddingRequest(1, now);
        var start = now.AddHours(1);
        var end = start.AddHours(1);
        Assert.Equal(BiddingRequestStatus.Draft, request.StatusAt(now));

        request.Publish(1, 60, start, end, now);

        Assert.Equal(BiddingRequestStatus.Scheduled, request.StatusAt(start.AddTicks(-1)));
        Assert.False(request.CanAcceptBidsAt(start.AddTicks(-1)));
        Assert.True(request.CanAcceptBidsAt(start));
        Assert.True(request.CanAcceptBidsAt(end.AddTicks(-1)));
        Assert.False(request.CanAcceptBidsAt(end));
        Assert.Equal(BiddingRequestStatus.Closed, request.StatusAt(end));
        Assert.Equal(BiddingRequestStatus.Scheduled, request.Status);
    }

    [Fact]
    public void CancellationPreservesDatesAndSettingsAndOverridesEffectiveStatus()
    {
        var now = DateTimeOffset.UnixEpoch;
        var request = new BiddingRequest(1, now);
        var end = now.AddHours(1);
        request.Publish(4, 60, now, end, now);
        request.Cancel("No longer needed", now.AddMinutes(1));

        Assert.Equal(4, request.SettingsVersionId);
        Assert.Equal(end, request.EndAtUtc);
        Assert.Equal(now, request.PublishedAtUtc);
        Assert.Equal(now.AddMinutes(1), request.CancelledAtUtc);
        Assert.Equal(BiddingRequestStatus.Cancelled, request.StatusAt(end));
        Assert.False(request.CanAcceptBidsAt(now.AddMinutes(1)));
    }

    [Theory]
    [InlineData("0", false)]
    [InlineData("-1", false)]
    [InlineData("1.001", false)]
    [InlineData("0.01", true)]
    [InlineData("9999999999999999.99", true)]
    [InlineData("10000000000000000", false)]
    public void BudgetsMatchSqlPrecision(string amount, bool valid) =>
        Assert.Equal(valid, new BiddingBudgetAttribute().IsValid(decimal.Parse(amount,
            System.Globalization.CultureInfo.InvariantCulture)));

    [Fact]
    public void DuplicateItemIdsAndOverflowingPagesAreRejected()
    {
        var draft = new SaveBiddingDraft
        {
            Items = [new() { Id = 1 }, new() { Id = 1 }]
        };
        Assert.Single(draft.Validate(new ValidationContext(draft)));
        var page = new BiddingRequestQuery { Page = int.MaxValue, PageSize = 100 };
        Assert.Single(page.Validate(new ValidationContext(page)));
    }

    [Fact]
    public void ScheduledInputRequiresExplicitOffsetAndNormalizesToUtc()
    {
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<SaveBiddingDraft>(
            """{"RequestedStartAtUtc":"2026-12-08T10:00:00"}"""));
        var input = JsonSerializer.Deserialize<SaveBiddingDraft>(
            """{"RequestedStartAtUtc":"2026-12-08T10:00:00+05:30"}""");
        Assert.Equal(new DateTimeOffset(2026, 12, 8, 4, 30, 0, TimeSpan.Zero), input!.RequestedStartAtUtc);
        Assert.Equal(TimeSpan.Zero, input.RequestedStartAtUtc!.Value.Offset);
    }
}
