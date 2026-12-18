using Ecommerce_Backend.Domain.Entities.Review;
using Ecommerce_Backend.Domain.Enums.Review;
using Xunit;

namespace Ecommerce.Backend.Supplier.Tests.Unit;

public sealed class ReviewDomainTests
{
    [Fact]
    public void NewReviewIsApproved()
    {
        var review = NewReview();
        Assert.Equal(ReviewModerationStatus.Approved, review.ModerationStatus);
    }

    [Fact]
    public void BuyerEditApprovesPreviouslyHiddenReviewAndClearsModerationDetails()
    {
        var review = NewReview();
        var admin = Guid.NewGuid();
        review.Moderate(ReviewModerationStatus.Hidden, "Needs revision", admin, DateTime.UtcNow);
        review.UpdateByBuyer(4, "Updated", DateTime.UtcNow);

        Assert.Equal(ReviewModerationStatus.Approved, review.ModerationStatus);
        Assert.Null(review.ModerationReason);
        Assert.Null(review.ModeratedByAdminUserId);
        Assert.Null(review.ModeratedAtUtc);
    }

    [Fact]
    public void ModerationAllowsOptionalReason()
    {
        var review = NewReview();
        review.Moderate(ReviewModerationStatus.Rejected, null, Guid.NewGuid(), DateTime.UtcNow);
        Assert.Equal(ReviewModerationStatus.Rejected, review.ModerationStatus);
        Assert.Null(review.ModerationReason);
    }

    private static Review NewReview() => new(Guid.NewGuid(), Guid.NewGuid(), 7, 5, "Useful", DateTime.UtcNow);
}
