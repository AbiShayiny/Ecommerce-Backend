using Ecommerce_Backend.Application.DTOs.Bidding;
using Ecommerce_Backend.Application.Repositories.Interfaces.Bidding;
using Ecommerce_Backend.Application.Services.Implementations.Bidding;
using Ecommerce_Backend.Domain.Entities.Bidding;
using Xunit;

namespace Ecommerce.Backend.Supplier.Tests.Unit;

public sealed class BiddingLifecycleTests
{
    private static readonly DateTimeOffset Start = DateTimeOffset.UnixEpoch.AddDays(1);
    private static readonly DateTimeOffset End = Start.AddMinutes(60);
    private static readonly BiddingLifecycleSettings Policy = new(1, 60, 10080, 1440, true, true, 1, 1440, 120, true, 30);

    [Theory]
    [InlineData(-1, BiddingRequestStatus.Scheduled, 1, 3601, true, false)]
    [InlineData(0, BiddingRequestStatus.Open, 0, 3600, true, true)]
    [InlineData(10, BiddingRequestStatus.Open, 0, 3590, true, true)]
    [InlineData(3600, BiddingRequestStatus.Closed, 0, 0, false, true)]
    [InlineData(10801, BiddingRequestStatus.Expired, 0, 0, false, false)]
    public void OneTimestampDeterminesEffectiveStatusCountdownsAndActions(int seconds, BiddingRequestStatus expected,
        int untilStart, int untilClose, bool canCancel, bool canCompare)
    {
        var now = Start.AddSeconds(seconds);
        var response = BiddingRequestService.ToLifecycle(new(Published(), Policy, new(0, 0)), now);
        Assert.Equal(expected, response.Status);
        Assert.Equal(now, response.ServerTimeUtc);
        Assert.Equal((long)untilStart, response.Countdowns.SecondsUntilStart);
        Assert.Equal((long)untilClose, response.Countdowns.SecondsUntilClose);
        Assert.Equal(End.AddMinutes(Policy.AwardWindowMinutes), response.Timestamps.AwardDeadlineUtc);
        Assert.Equal((long)Math.Max(0, 10800 - seconds), response.Countdowns.SecondsUntilAwardDeadline);
        Assert.Equal(canCancel, response.Actions.CanCancel);
        Assert.Equal(canCompare, response.Actions.CanCompare);
        Assert.Equal(canCompare, response.Actions.CanViewRanking);
        Assert.Equal(expected == BiddingRequestStatus.Open, response.FutureActions.ExtensionSubmissionAvailable);
        Assert.False(response.FutureActions.AwardSubmissionAvailable);
    }

    [Fact]
    public void CountdownRoundsAPositiveFractionUpAndClampsElapsedValues()
    {
        var request = Published();
        var almostStart = BiddingRequestService.ToLifecycle(new(request, Policy, new(0, 0)), Start.AddTicks(-1));
        var almostClose = BiddingRequestService.ToLifecycle(new(request, Policy, new(0, 0)), End.AddTicks(-1));
        Assert.Equal(1L, almostStart.Countdowns.SecondsUntilStart);
        Assert.Equal(1L, almostClose.Countdowns.SecondsUntilClose);
        Assert.Equal(0L, almostClose.Countdowns.SecondsUntilStart);
    }

    [Fact]
    public void OverflowingAwardDeadlineIsUnavailable()
    {
        var end = DateTimeOffset.MaxValue;
        var start = end.AddMinutes(-60);
        var request = new BiddingRequest(1, start);
        request.Publish(1, 60, start, end, start);
        var response = BiddingRequestService.ToLifecycle(new(request, Policy, new(0, 0)), start);
        Assert.Null(response.Timestamps.AwardDeadlineUtc);
        Assert.Null(response.Countdowns.SecondsUntilAwardDeadline);
        Assert.Equal(3600L, response.Countdowns.SecondsUntilClose);
    }

    [Fact]
    public void DraftAndCancelledRequestsHaveNoLiveCountdowns()
    {
        var draft = new BiddingRequest(1, Start);
        draft.Edit("Draft", "Private", null, null, Start.AddHours(1), Start);
        var response = BiddingRequestService.ToLifecycle(new(draft, null, new(0, 0)), Start);
        Assert.True(response.Actions.CanEditDraft && response.Actions.CanDeleteDraft && response.Actions.CanPublish);
        Assert.Null(response.PinnedSettings);
        Assert.Null(response.Timestamps.StartAtUtc);
        Assert.Equal(Start.AddHours(1), response.Timestamps.RequestedStartAtUtc);
        Assert.Equal(new BiddingLifecycleCountdowns(null, null, null), response.Countdowns);

        var request = Published();
        request.Cancel("Private", Start.AddMinutes(5));
        response = BiddingRequestService.ToLifecycle(new(request, Policy, new(0, 0)), End.AddDays(7));
        Assert.Equal(BiddingRequestStatus.Cancelled, response.Status);
        Assert.Equal(End, response.Timestamps.EndAtUtc);
        Assert.Equal(Start.AddMinutes(5), response.Timestamps.CancelledAtUtc);
        Assert.Equal(new BiddingLifecycleCountdowns(null, null, null), response.Countdowns);
        Assert.False(response.Actions.CanCancel);
        Assert.False(response.Actions.CanCompare);
    }

    [Fact]
    public void ExtensionAvailabilityAndEffectiveDurationFollowPersistedDeadlineAndUsage()
    {
        var request = Published();
        request.ExtendDeadline(End.AddMinutes(45), Start.AddMinutes(1));
        var now = End.AddMinutes(1);
        var available = BiddingRequestService.ToLifecycle(new(request, Policy with { MaximumExtensions = 2 }, new(0, 0), 1), now);
        var exhausted = BiddingRequestService.ToLifecycle(new(request, Policy, new(0, 0), 1), now);
        Assert.Equal(BiddingRequestStatus.Open, available.Status);
        Assert.Equal(60, available.DurationMinutes);
        Assert.Equal(105L, available.TotalEffectiveDurationMinutes);
        Assert.Equal(2640L, available.Countdowns.SecondsUntilClose);
        Assert.Equal(1, available.Extensions.ExtensionsRemaining);
        Assert.True(available.FutureActions.ExtensionSubmissionAvailable);
        Assert.False(exhausted.FutureActions.ExtensionSubmissionAvailable);
        Assert.Equal(0, exhausted.Extensions.ExtensionsRemaining);
        Assert.NotNull(exhausted.Extensions.UnavailableReason);
    }

    [Fact]
    public void DeadlineMathAddsToPreviousDeadlineAndRejectsOverflow()
    {
        Assert.Equal(End.AddMinutes(15), BiddingRequestService.AddDeadlineMinutes(End, 15));
        Assert.Equal(DateTimeOffset.MaxValue,
            BiddingRequestService.AddDeadlineMinutes(DateTimeOffset.MaxValue.AddMinutes(-1), 1));
        Assert.Null(BiddingRequestService.AddDeadlineMinutes(DateTimeOffset.MaxValue.AddMinutes(-1), 2));
    }

    private static BiddingRequest Published()
    {
        var request = new BiddingRequest(1, Start.AddMinutes(-1));
        request.Publish(1, 60, Start, End, request.CreatedAtUtc);
        return request;
    }
}
