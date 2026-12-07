using Ecommerce_Backend.Application.DTOs.Bidding;
using Ecommerce_Backend.Application.Validators.Bidding;
using Xunit;

namespace Ecommerce.Backend.Supplier.Tests.Unit;

public sealed class BiddingSettingsValidationTests
{
    private readonly UpdateBiddingSettingsRequestValidator _validator = new();

    private static UpdateBiddingSettingsRequest ValidRequest => new()
    {
        ExpectedCurrentVersionId = 1,
        ChangeReason = "Adjust bidding policy",
        Settings = new BiddingSettingsResponse
        {
            MinimumDurationMinutes = 60,
            MaximumDurationMinutes = 10_080,
            DefaultDurationMinutes = 1_440,
            AwardWindowMinutes = 2_880,
            AllowScheduledBidding = true,
            AllowExtensions = true,
            MaximumExtensions = 1,
            MaximumExtensionMinutes = 1_440,
            EnableDeadlineReminders = true,
            ReminderBeforeMinutes = 30
        }
    };

    [Theory]
    [InlineData(0, 1440, 10080, 2880)]
    [InlineData(61, 60, 10080, 2880)]
    [InlineData(60, 1440, 1000, 2880)]
    [InlineData(60, 1440, int.MaxValue, 2880)]
    [InlineData(60, 1440, 10080, 0)]
    [InlineData(60, 1440, 10080, int.MaxValue)]
    public void InvalidDurationsAreRejected(int minimum, int standard, int maximum, int awardWindow)
    {
        var request = ValidRequest;
        Assert.False(_validator.Validate(request with
        {
            Settings = request.Settings with
            {
                MinimumDurationMinutes = minimum,
                DefaultDurationMinutes = standard,
                MaximumDurationMinutes = maximum,
                AwardWindowMinutes = awardWindow
            }
        }).IsValid);
    }

    [Theory]
    [InlineData(true, 1, 1440, true)]
    [InlineData(false, 0, 0, true)]
    [InlineData(true, 0, 1440, false)]
    [InlineData(true, 1, 0, false)]
    [InlineData(false, -1, 0, false)]
    [InlineData(false, 0, -1, false)]
    [InlineData(false, 1, 10081, false)]
    [InlineData(true, 1001, 30, false)]
    public void ExtensionRulesApply(bool enabled, int count, int minutes, bool valid)
    {
        var request = ValidRequest;
        Assert.Equal(valid, _validator.Validate(request with
        {
            Settings = request.Settings with
            {
                AllowExtensions = enabled,
                MaximumExtensions = count,
                MaximumExtensionMinutes = minutes
            }
        }).IsValid);
    }

    [Theory]
    [InlineData(true, 59, true)]
    [InlineData(true, 60, false)]
    [InlineData(true, 0, false)]
    [InlineData(false, 0, true)]
    [InlineData(false, -1, false)]
    public void ReminderRulesApply(bool enabled, int minutes, bool valid)
    {
        var request = ValidRequest;
        Assert.Equal(valid, _validator.Validate(request with
        {
            Settings = request.Settings with
            {
                EnableDeadlineReminders = enabled,
                ReminderBeforeMinutes = minutes
            }
        }).IsValid);
    }

    [Theory]
    [InlineData(0, "A reason")]
    [InlineData(1, "   ")]
    [InlineData(1, null)]
    public void UpdateRequiresVersionAndReason(long version, string? reason) =>
        Assert.False(_validator.Validate(ValidRequest with
        {
            ExpectedCurrentVersionId = version,
            ChangeReason = reason!
        }).IsValid);
}
