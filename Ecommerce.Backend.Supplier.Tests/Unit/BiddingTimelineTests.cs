using Ecommerce_Backend.Application.DTOs.Bidding;
using Ecommerce_Backend.Application.Services.Implementations.Bidding;
using Ecommerce_Backend.Domain.Entities.Bidding;
using Xunit;

namespace Ecommerce.Backend.Supplier.Tests.Unit;

public sealed class BiddingTimelineTests
{
    private static readonly DateTimeOffset Start = DateTimeOffset.UnixEpoch.AddDays(1);
    private static readonly DateTimeOffset End = Start.AddHours(1);

    [Fact]
    public void ScheduledOpeningAndCurrentClosingMoveToHistoryAtTheirExactBoundaries()
    {
        var request = Published();
        var scheduled = BiddingRequestService.TimelineMilestones(request, 120, Start.AddTicks(-1));
        Assert.Equal(BiddingRequestStatus.Scheduled, scheduled.Status);
        Assert.Null(scheduled.OpenedAt);
        Assert.Equal(new[]
        {
            new BiddingTimelineMilestone(BiddingTimelineMilestoneType.ScheduledOpening, Start),
            new BiddingTimelineMilestone(BiddingTimelineMilestoneType.BiddingDeadline, End),
            new BiddingTimelineMilestone(BiddingTimelineMilestoneType.CalculatedAwardDeadline, End.AddHours(2))
        }, scheduled.Upcoming);

        var open = BiddingRequestService.TimelineMilestones(request, 120, Start);
        Assert.Equal(BiddingRequestStatus.Open, open.Status);
        Assert.Equal(Start, open.OpenedAt);
        Assert.Null(open.ClosedAt);

        request.ExtendDeadline(End.AddHours(1), Start.AddMinutes(5));
        var originalEnd = BiddingRequestService.TimelineMilestones(request, 120, End);
        Assert.Equal(BiddingRequestStatus.Open, originalEnd.Status);
        Assert.Null(originalEnd.ClosedAt);
        Assert.Equal(End.AddHours(1), originalEnd.Upcoming[0].ExpectedAtUtc);

        var closing = BiddingRequestService.TimelineMilestones(request, 120, End.AddHours(1));
        Assert.Equal(BiddingRequestStatus.Closed, closing.Status);
        Assert.Equal(End.AddHours(1), closing.ClosedAt);
        Assert.Equal(End.AddHours(3), Assert.Single(closing.Upcoming).ExpectedAtUtc);
        Assert.Empty(BiddingRequestService.TimelineMilestones(request, 120, End.AddHours(3)).Upcoming);
    }

    [Theory]
    [InlineData(-1, false)]
    [InlineData(0, false)]
    [InlineData(1, true)]
    public void CancellationOnlyRetainsOpeningIfTheStartPrecededCancellation(int minutesAfterStart, bool opened)
    {
        var request = Published();
        request.Cancel("Cancelled", Start.AddMinutes(minutesAfterStart));
        var result = BiddingRequestService.TimelineMilestones(request, 120, End.AddMinutes(1));

        Assert.Equal(BiddingRequestStatus.Cancelled, result.Status);
        Assert.Equal(opened ? Start : (DateTimeOffset?)null, result.OpenedAt);
        Assert.Null(result.ClosedAt);
        Assert.Empty(result.Upcoming);
    }

    private static BiddingRequest Published()
    {
        var request = new BiddingRequest(1, Start.AddHours(-2));
        request.Publish(1, 60, Start, End, Start.AddHours(-1));
        return request;
    }
}
