using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Ecommerce_Backend.Application.DTOs.Bidding;
using Ecommerce_Backend.Application.Repositories.Interfaces.Bidding;
using Ecommerce_Backend.Application.Services.Implementations.Bidding;
using Ecommerce_Backend.Domain.Entities.Bidding;
using Xunit;

namespace Ecommerce.Backend.Supplier.Tests.Unit;

public sealed class SupplierBiddingOpportunityTests
{
    [Fact]
    public void QueryDefaultsMatchTheOpportunityContract()
    {
        var query = new SupplierBiddingOpportunityQuery();
        Assert.Equal(1, query.Page);
        Assert.Equal(25, query.PageSize);
        Assert.Null(query.CategoryId);
        Assert.Empty(Validate(query));
    }

    [Theory]
    [InlineData(1, 1, null, true)]
    [InlineData(1, 100, 5, true)]
    [InlineData(0, 25, null, false)]
    [InlineData(1, 0, null, false)]
    [InlineData(1, 101, null, false)]
    [InlineData(1, 25, 0, false)]
    [InlineData(int.MaxValue, 100, null, false)]
    [InlineData(int.MaxValue, 1, null, true)]
    public void QueryValidatesPagingCategoryAndOffset(int page, int pageSize, int? categoryId, bool expectedValid)
    {
        var query = new SupplierBiddingOpportunityQuery { Page = page, PageSize = pageSize, CategoryId = categoryId };
        Assert.Equal(expectedValid, Validate(query).Count == 0);
    }

    [Fact]
    public async Task ServiceCapturesOneUtcInstantAndUsesAuthenticatedUserId()
    {
        var now = new DateTimeOffset(2026, 12, 8, 12, 30, 0, TimeSpan.FromHours(5.5));
        var repository = new RecordingRepository();
        var service = new SupplierBiddingOpportunityService(repository, new FixedTimeProvider(now));
        var query = new SupplierBiddingOpportunityQuery { Page = 2, PageSize = 10, CategoryId = 7 };
        var userId = Guid.NewGuid();

        await service.ListAsync(userId, query, CancellationToken.None);

        Assert.Equal(userId, repository.UserId);
        Assert.Same(query, repository.Query);
        Assert.Equal(now.ToUniversalTime(), repository.NowUtc);
    }

    [Fact]
    public async Task DetailServiceCapturesUtcAndForwardsAuthenticatedIdentityAndId()
    {
        var now = new DateTimeOffset(2026, 12, 8, 12, 30, 0, TimeSpan.FromHours(5.5));
        var repository = new RecordingRepository();
        var service = new SupplierBiddingOpportunityService(repository, new FixedTimeProvider(now));
        var userId = Guid.NewGuid();

        await service.GetByIdAsync(userId, 42, CancellationToken.None);

        Assert.Equal(userId, repository.UserId);
        Assert.Equal((long?)42, repository.OpportunityId);
        Assert.Equal(now.ToUniversalTime(), repository.DetailNowUtc);
    }

    [Fact]
    public async Task DetailServiceRejectsEmptyIdentityAndInvalidIdsBeforeRepository()
    {
        var repository = new RecordingRepository();
        var service = new SupplierBiddingOpportunityService(repository, new FixedTimeProvider(DateTimeOffset.UtcNow));

        Assert.Null(await service.GetByIdAsync(Guid.Empty, 42, CancellationToken.None));
        Assert.Null(await service.GetByIdAsync(Guid.NewGuid(), 0, CancellationToken.None));
        Assert.Null(repository.UserId);
        Assert.Null(repository.OpportunityId);
    }

    [Fact]
    public void DetailResponseContainsOnlyApprovedFields()
    {
        var response = new SupplierBiddingOpportunityDetailResponse(
            42, BiddingRequestStatus.Open, DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch.AddHours(1),
            [new SupplierBiddingOpportunityItemResponse(9, 3, "Electronics", 2)]);
        var json = JsonSerializer.Serialize(response, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        foreach (var field in new[] { "id", "status", "startAtUtc", "endAtUtc", "categoryId", "categoryName", "quantity" })
            Assert.Contains($"\"{field}\"", json, StringComparison.Ordinal);
        foreach (var field in new[] { "buyerId", "buyerUserId", "email", "phone", "targetBudget", "deliveryLocation", "title", "productName", "specifications", "referenceProductId", "supplierId", "rowVersion" })
            Assert.DoesNotContain($"\"{field}\"", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task EmptyPrincipalIdentityDoesNotReachTheRepository()
    {
        var repository = new RecordingRepository();
        var service = new SupplierBiddingOpportunityService(repository, new FixedTimeProvider(DateTimeOffset.UtcNow));
        var result = await service.ListAsync(Guid.Empty, new SupplierBiddingOpportunityQuery(), CancellationToken.None);
        Assert.Null(result);
        Assert.Null(repository.UserId);
    }

    [Fact]
    public void ResponseContainsOnlyApprovedOpportunityFields()
    {
        var response = new SupplierBiddingOpportunityPage(
            [new SupplierBiddingOpportunityResponse(42, BiddingRequestStatus.Open,
                DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch.AddHours(1),
                [new SupplierBiddingOpportunityItemResponse(9, 3, "Electronics", 2)])], 1, 25, 1, 1);
        var json = JsonSerializer.Serialize(response, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        foreach (var field in new[] { "id", "status", "startAtUtc", "endAtUtc", "categoryId", "categoryName", "quantity" })
            Assert.Contains($"\"{field}\"", json, StringComparison.Ordinal);
        foreach (var field in new[] { "buyerId", "buyerUserId", "email", "phone", "targetBudget", "deliveryLocation", "title", "productName", "specifications", "supplierId", "rowVersion" })
            Assert.DoesNotContain($"\"{field}\"", json, StringComparison.OrdinalIgnoreCase);
    }

    private static List<ValidationResult> Validate(SupplierBiddingOpportunityQuery query)
    {
        var results = new List<ValidationResult>();
        Validator.TryValidateObject(query, new ValidationContext(query), results, validateAllProperties: true);
        return results;
    }

    private sealed class RecordingRepository : ISupplierBiddingOpportunityRepository
    {
        public Guid? UserId { get; private set; }
        public SupplierBiddingOpportunityQuery? Query { get; private set; }
        public DateTimeOffset? NowUtc { get; private set; }
        public long? OpportunityId { get; private set; }
        public DateTimeOffset? DetailNowUtc { get; private set; }

        public Task<SupplierBiddingOpportunityPage?> ListAsync(
            Guid applicationUserId, SupplierBiddingOpportunityQuery query,
            DateTimeOffset nowUtc, CancellationToken cancellationToken)
        {
            UserId = applicationUserId;
            Query = query;
            NowUtc = nowUtc;
            return Task.FromResult<SupplierBiddingOpportunityPage?>(null);
        }

        public Task<SupplierBiddingOpportunityDetailResponse?> GetByIdAsync(
            Guid applicationUserId, long opportunityId,
            DateTimeOffset nowUtc, CancellationToken cancellationToken)
        {
            UserId = applicationUserId;
            OpportunityId = opportunityId;
            DetailNowUtc = nowUtc;
            return Task.FromResult<SupplierBiddingOpportunityDetailResponse?>(null);
        }
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
