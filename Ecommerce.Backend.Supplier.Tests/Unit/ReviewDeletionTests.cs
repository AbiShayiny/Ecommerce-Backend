using System.Security.Claims;
using Ecommerce_Backend.Application.Repositories.Interfaces.Review;
using Ecommerce_Backend.Application.Services.Implementations.Review;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Application.Validators.Review;
using Ecommerce_Backend.Configuration;
using Ecommerce_Backend.Controllers.Review;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Ecommerce.Backend.Supplier.Tests.Unit;

public sealed class ReviewDeletionTests
{
    [Theory]
    [InlineData(ReviewDeletionOutcome.Deleted, 204)]
    [InlineData(ReviewDeletionOutcome.NotFound, 404)]
    [InlineData(ReviewDeletionOutcome.Unauthorized, 401)]
    [InlineData(ReviewDeletionOutcome.Forbidden, 403)]
    [InlineData(ReviewDeletionOutcome.ConcurrentDelete, 409)]
    public async Task MapsRepositoryOutcomeAndForwardsOnlyRouteTarget(ReviewDeletionOutcome outcome, int status)
    {
        var repository = new Repository(outcome);
        var (controller, account, sessionId) = CreateController(repository);
        using var source = new CancellationTokenSource();
        var result = await controller.Delete(42, source.Token);
        Assert.Equal(status, ResultStatus(result));
        Assert.Equal((42L, account, sessionId, source.Token), repository.Received!.Value);
        if (outcome == ReviewDeletionOutcome.Deleted)
        {
            Assert.IsType<NoContentResult>(result);
        }
        if (outcome == ReviewDeletionOutcome.ConcurrentDelete)
        {
            var details = Assert.IsType<ProblemDetails>(Assert.IsAssignableFrom<ObjectResult>(result).Value);
            Assert.Equal("ConcurrentDelete", details.Extensions["code"]);
        }
    }

    [Fact]
    public async Task InvalidIdAndMissingAccountDoNotReachRepository()
    {
        var repository = new Repository(ReviewDeletionOutcome.Deleted);
        var (controller, _, _) = CreateController(repository);
        var invalid = Assert.IsAssignableFrom<ObjectResult>(await controller.Delete(0, default));
        Assert.Contains("reviewId", Assert.IsType<ValidationProblemDetails>(invalid.Value).Errors.Keys);
        controller.HttpContext.Features.Set<AuthenticatedJwtAccount>(null);
        Assert.IsType<UnauthorizedResult>(await controller.Delete(42, default));
        Assert.Null(repository.Received);
    }

    [Fact]
    public async Task MissingIfMatchReturnsPreconditionRequiredWithoutRepositoryAccess()
    {
        var repository = new Repository(ReviewDeletionOutcome.Deleted);
        var (controller, _, _) = CreateController(repository);
        controller.Request.Headers.Remove("If-Match");
        var result = await controller.Delete(42, default);
        Assert.Equal(428, ResultStatus(result));
        Assert.Null(repository.Received);
    }

    [Fact]
    public async Task CancelledRequestDoesNotReachRepository()
    {
        var repository = new Repository(ReviewDeletionOutcome.Deleted);
        var (controller, _, _) = CreateController(repository);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => controller.Delete(42, new CancellationToken(true)));
        Assert.Null(repository.Received);
    }

    [Theory]
    [InlineData(false, 500)]
    [InlineData(true, 503)]
    public async Task DependencyErrorsReturnGenericProblems(bool temporary, int status)
    {
        var exception = temporary ? (Exception)new TimeoutException("private details") : new InvalidOperationException("private details");
        var (controller, _, _) = CreateController(new Repository(ReviewDeletionOutcome.Deleted, exception));
        var result = await controller.Delete(42, default);
        Assert.Equal(status, ResultStatus(result));
        var details = Assert.IsType<ProblemDetails>(Assert.IsAssignableFrom<ObjectResult>(result).Value);
        Assert.Null(details.Detail);
        Assert.DoesNotContain("private", details.Title);
    }

    private static int? ResultStatus(IActionResult result) =>
        result is ForbidResult ? 403 :
            Assert.IsAssignableFrom<Microsoft.AspNetCore.Mvc.Infrastructure.IStatusCodeActionResult>(result).StatusCode;

    private static (ReviewsController Controller, AuthenticatedJwtAccount Account, Guid SessionId) CreateController(Repository repository)
    {
        var account = new AuthenticatedJwtAccount(Guid.NewGuid(), 2);
        var sessionId = Guid.NewGuid();
        var context = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(JwtOptions.SessionClaimType, sessionId.ToString())], "test"))
        };
        context.Features.Set(account);
        context.Request.Headers.IfMatch = "\"review-639029376000000000\"";
        return (new ReviewsController(null!, new ReviewDeletionService(repository),
            new UpdateReviewRequestValidator(), NullLogger<ReviewsController>.Instance, null!)
        {
            ControllerContext = new ControllerContext { HttpContext = context }
        }, account, sessionId);
    }

    private sealed class Repository(ReviewDeletionOutcome outcome, Exception? exception = null) : IReviewDeletionRepository
    {
        public (long, AuthenticatedJwtAccount, Guid, CancellationToken)? Received { get; private set; }

        public Task<ReviewDeletionOutcome> DeleteAsync(long reviewId, AuthenticatedJwtAccount account, Guid sessionId,
            CancellationToken cancellationToken, long? expectedVersionTicks = null)
        {
            Received = (reviewId, account, sessionId, cancellationToken);
            return exception is null ? Task.FromResult(outcome) : Task.FromException<ReviewDeletionOutcome>(exception);
        }
    }
}
