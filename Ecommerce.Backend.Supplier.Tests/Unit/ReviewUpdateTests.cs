using System.Text.Json;
using Ecommerce_Backend.Application.DTOs.Review;
using Ecommerce_Backend.Application.Repositories.Implementations.Review;
using Ecommerce_Backend.Application.Repositories.Interfaces.Review;
using Ecommerce_Backend.Application.Services.Implementations.Review;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Application.Validators.Review;
using Ecommerce_Backend.Domain.Entities.Review;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Ecommerce.Backend.Supplier.Tests.Unit;

public sealed class ReviewUpdateTests
{
    private static readonly DateTimeOffset Created = new(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("  ", null)]
    [InlineData("  <p>literal</p>  ", "<p>literal</p>")]
    public void RealChangesPreserveOriginalAssociationAndCreation(string? comment, string? normalized)
    {
        var order = Guid.NewGuid();
        var review = Review.Create(order, 1, 5, "old", Created);
        var modified = Created.AddDays(1);
        Assert.True(review.Update(4, comment, modified));
        Assert.Equal(order, review.OrderId);
        Assert.Equal(1, review.ProductId);
        Assert.Equal(Created, review.CreatedAtUtc);
        Assert.Equal(4, review.Rating);
        Assert.Equal(normalized, review.Comment);
        Assert.Equal(modified, review.ModifiedAtUtc);
        Assert.False(review.Update(4, comment, modified.AddDays(1)));
        Assert.Equal(modified, review.ModifiedAtUtc);
    }

    [Fact]
    public void FirstNoOpLeavesModificationTimeNull()
    {
        var review = Review.Create(Guid.NewGuid(), 1, 5, null, Created);
        Assert.False(review.Update(5, " ", Created.AddDays(1)));
        Assert.Null(review.ModifiedAtUtc);
    }

    [Theory]
    [InlineData(0, 0, false)]
    [InlineData(6, 0, false)]
    [InlineData(1, 1000, true)]
    [InlineData(5, 1001, false)]
    [InlineData(5, 0, true)]
    public void ValidatesRatingAndRawCommentLength(int rating, int length, bool valid) =>
        Assert.Equal(valid, new UpdateReviewRequestValidator().Validate(new UpdateReviewRequest
        {
            Rating = rating, Comment = new string(' ', length)
        }).IsValid);

    [Theory]
    [InlineData("""{"rating":4,"createdAtUtc":"synthetic"}""")]
    [InlineData("""{"rating":4,"unrecognized":null}""")]
    [InlineData("""{"rating":"4"}""")]
    public void StrictDtoRejectsProtectedUnknownAndNonIntegerFields(string json) =>
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<UpdateReviewRequest>(json,
            new JsonSerializerOptions(JsonSerializerDefaults.Web)));

    [Fact]
    public void MissingRatingFailsValidation()
    {
        var request = JsonSerializer.Deserialize<UpdateReviewRequest>("{}");
        Assert.False(new UpdateReviewRequestValidator().Validate(request!).IsValid);
    }

    [Fact]
    public async Task SafelyMapsUpdatedEntity()
    {
        var entity = Review.Create(Guid.NewGuid(), 1, 3, "original", Created);
        entity.Update(4, " new comment ", Created.AddDays(1));
        var repository = new StubRepository(new(ReviewUpdateOutcome.Success, entity));
        var result = await new ReviewUpdateService(repository).UpdateAsync(3,
            new UpdateReviewRequest { Rating = 4, Comment = " new comment " }, new(Guid.NewGuid(), 1), Guid.NewGuid(), default);
        Assert.Equal(ReviewUpdateOutcome.Success, result.Outcome);
        Assert.NotNull(result.Review);
        Assert.Equal(4, result.Review.Rating);
        Assert.Equal("new comment", result.Review.Comment);
        Assert.Equal("Anonymous", result.Review.ReviewerDisplayName);
        Assert.Equal(Created, result.Review.CreatedAtUtc);
        Assert.Equal(3L, repository.RequestedId);
    }

    [Theory]
    [InlineData(ReviewUpdateOutcome.NotFound)]
    [InlineData(ReviewUpdateOutcome.Unauthorized)]
    [InlineData(ReviewUpdateOutcome.Forbidden)]
    [InlineData(ReviewUpdateOutcome.ConcurrentUpdate)]
    public async Task RejectionsReturnNoReview(ReviewUpdateOutcome outcome)
    {
        var result = await new ReviewUpdateService(new StubRepository(new(outcome))).UpdateAsync(3,
            new UpdateReviewRequest { Rating = 1 }, new(Guid.NewGuid(), 1), Guid.NewGuid(), default);
        Assert.Equal(outcome, result.Outcome);
        Assert.Null(result.Review);
    }

    [Fact]
    public async Task InvalidIdAndCancellationDoNotReachRepository()
    {
        var repository = new StubRepository(new(ReviewUpdateOutcome.NotFound));
        var service = new ReviewUpdateService(repository);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => service.UpdateAsync(0,
            new UpdateReviewRequest { Rating = 1 }, new(Guid.NewGuid(), 1), Guid.NewGuid(), default));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.UpdateAsync(3,
            new UpdateReviewRequest { Rating = 1 }, new(Guid.NewGuid(), 1), Guid.NewGuid(), new CancellationToken(true)));
        Assert.Null(repository.RequestedId);
    }

    [Fact]
    public void RecognizesEfConcurrencyButDoesNotTreatOtherFailuresAsConflicts()
    {
        Assert.True(OwnedReviewQueries.IsConcurrencyConflict(new DbUpdateConcurrencyException()));
        Assert.False(OwnedReviewQueries.IsConcurrencyConflict(new DbUpdateException("generic")));
        Assert.False(OwnedReviewQueries.IsConcurrencyConflict(new TimeoutException()));
    }

    private sealed class StubRepository(ReviewUpdatePersistenceResult result) : IReviewUpdateRepository
    {
        public long? RequestedId { get; private set; }

        public Task<ReviewUpdatePersistenceResult> UpdateAsync(long reviewId, int rating, string? comment,
            AuthenticatedJwtAccount account, Guid sessionId, CancellationToken cancellationToken, long? expectedVersionTicks = null)
        {
            RequestedId = reviewId;
            return Task.FromResult(result);
        }
    }
}
