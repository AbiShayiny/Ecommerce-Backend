using Ecommerce_Backend.Application.DTOs.Review;
using Ecommerce_Backend.Application.Repositories.Implementations.Review;
using Ecommerce_Backend.Application.Repositories.Interfaces.Review;
using Ecommerce_Backend.Application.Services.Implementations.Review;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Application.Validators.Review;
using Ecommerce_Backend.Domain.Entities.Order;
using Ecommerce_Backend.Domain.Entities.Review;
using Ecommerce_Backend.Domain.Enums.Payment;
using Xunit;

namespace Ecommerce.Backend.Supplier.Tests.Unit;

public sealed class ReviewCreationTests
{
    [Theory]
    [InlineData(PaymentMethod.OnlinePaymentAndCollect)]
    [InlineData(PaymentMethod.PayOnCollection)]
    public void RequiresBothConfirmedPaymentAndCompletedCollection(PaymentMethod method)
    {
        var now = new FixedTime().GetUtcNow();
        var order = Order.FromCheckout(Guid.NewGuid(), 1, "LKR", method, Guid.NewGuid(),
            [new OrderItem(1, "Product", 1, 10m)], new("Synthetic address", "District", null), now);
        var payment = Assert.IsType<Ecommerce_Backend.Domain.Entities.Payment.Payment>(order.Payment);
        Assert.False(order.HasVerifiedReviewPurchase());
        if (method == PaymentMethod.OnlinePaymentAndCollect)
        {
            payment.SubmitTransactionReference("synthetic reference");
            Assert.False(order.HasVerifiedReviewPurchase());
        }

        payment.ConfirmReceipt(Guid.NewGuid(), now);
        Assert.False(order.HasVerifiedReviewPurchase());
        order.MarkPaymentConfirmed();
        Assert.False(order.HasVerifiedReviewPurchase());
        Assert.Equal(PickupTransition.Applied, order.MarkReadyForPickup(now));
        Assert.False(order.HasVerifiedReviewPurchase());
        Assert.Equal(PickupTransition.Applied, order.ConfirmCollection(now));
        Assert.True(order.HasVerifiedReviewPurchase());
    }

    [Theory]
    [InlineData(0, 5, false)]
    [InlineData(1, 0, false)]
    [InlineData(1, 6, false)]
    [InlineData(1, 1, true)]
    [InlineData(1, 5, true)]
    public void RequiresValidProductAndRating(int productId, int rating, bool valid) =>
        Assert.Equal(valid, new CreateReviewRequestValidator().Validate(new CreateReviewRequest
        {
            ProductId = productId, Rating = rating
        }).IsValid);

    [Theory]
    [InlineData(1000, true)]
    [InlineData(1001, false)]
    public void EnforcesCommentLength(int length, bool valid) =>
        Assert.Equal(valid, new CreateReviewRequestValidator().Validate(new CreateReviewRequest
        {
            ProductId = 1, Rating = 5, Comment = new string('x', length)
        }).IsValid);

    [Theory]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("\t ", null)]
    [InlineData("  <b>plain</b> ", "<b>plain</b>")]
    public async Task MapsReviewWithServerTimestampAndAnonymousLabel(string? comment, string? expected)
    {
        var orderId = Guid.NewGuid();
        var sessionId = Guid.NewGuid();
        var account = new AuthenticatedJwtAccount(Guid.NewGuid(), 7);
        var clock = new FixedTime();
        var repository = new Repository(ReviewCreationOutcome.Created);
        var result = await new ReviewCreationService(repository, clock).CreateAsync(orderId,
            new CreateReviewRequest { ProductId = 4, Rating = 5, Comment = comment }, account, sessionId, default);

        Assert.Equal(ReviewCreationOutcome.Created, result.Outcome);
        Assert.NotNull(result.Review);
        Assert.Equal(orderId, repository.Saved!.OrderId);
        Assert.Equal(4, repository.Saved.ProductId);
        Assert.Equal(account, repository.Account);
        Assert.Equal(sessionId, repository.SessionId);
        Assert.Equal(expected, result.Review.Comment);
        Assert.Equal(clock.GetUtcNow(), result.Review.CreatedAtUtc);
        Assert.Equal("Anonymous", result.Review.ReviewerDisplayName);
        Assert.Null(repository.Saved.ModifiedAtUtc);
    }

    [Theory]
    [InlineData(ReviewCreationOutcome.NotFound)]
    [InlineData(ReviewCreationOutcome.PurchaseNotEligible)]
    [InlineData(ReviewCreationOutcome.ReviewAlreadyExists)]
    [InlineData(ReviewCreationOutcome.Forbidden)]
    [InlineData(ReviewCreationOutcome.Unauthorized)]
    public async Task RejectedCreationHasNoResponseReview(ReviewCreationOutcome outcome)
    {
        var result = await new ReviewCreationService(new Repository(outcome), new FixedTime())
            .CreateAsync(Guid.NewGuid(), new CreateReviewRequest { ProductId = 1, Rating = 5 },
                new(Guid.NewGuid(), 0), Guid.NewGuid(), default);
        Assert.Equal(outcome, result.Outcome);
        Assert.Null(result.Review);
    }

    [Fact]
    public async Task AlreadyCancelledRequestDoesNotReachRepository()
    {
        var repository = new Repository(ReviewCreationOutcome.Created);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new ReviewCreationService(repository, new FixedTime()).CreateAsync(Guid.NewGuid(),
                new CreateReviewRequest { ProductId = 1, Rating = 5 }, new(Guid.NewGuid(), 0),
                Guid.NewGuid(), new CancellationToken(true)));
        Assert.Null(repository.Saved);
    }

    [Theory]
    [InlineData(2601, "Cannot insert duplicate key row in object 'dbo.Reviews' with unique index 'IX_Reviews_OrderId_ProductId'.", true)]
    [InlineData(2627, "Violation of UNIQUE KEY constraint 'IX_Reviews_OrderId_ProductId' on object 'dbo.Reviews'.", true)]
    [InlineData(2601, "Cannot insert duplicate key row in object 'dbo.Products' with unique index 'IX_Reviews_OrderId_ProductId'.", false)]
    [InlineData(2627, "Object 'dbo.Reviews', index 'PK_Reviews'.", false)]
    [InlineData(547, "Object 'dbo.Reviews', index 'IX_Reviews_OrderId_ProductId'.", false)]
    public void MapsOnlyExpectedSqlDuplicate(int number, string message, bool isDuplicate) =>
        Assert.Equal(isDuplicate, ReviewCreationRepository.IsDuplicateReview(number, message));

    private sealed class FixedTime : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 12, 5, 10, 0, 0, TimeSpan.Zero);
    }

    private sealed class Repository(ReviewCreationOutcome outcome) : IReviewCreationRepository
    {
        public Review? Saved { get; private set; }
        public AuthenticatedJwtAccount? Account { get; private set; }
        public Guid SessionId { get; private set; }

        public Task<ReviewCreationOutcome> CreateAsync(
            Review review, AuthenticatedJwtAccount account, Guid sessionId, CancellationToken cancellationToken)
        {
            Saved = review;
            Account = account;
            SessionId = sessionId;
            return Task.FromResult(outcome);
        }
    }
}
