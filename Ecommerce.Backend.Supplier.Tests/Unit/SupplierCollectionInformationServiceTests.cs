using Ecommerce_Backend.Application.DTOs.Supplier;
using Ecommerce_Backend.Application.Services.Implementations.Supplier;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Application.Validators.Supplier;
using Xunit;
using Ecommerce.Backend.Supplier.Tests.TestDoubles;
using SupplierApprovalStatus = Ecommerce_Backend.Domain.Enums.Supplier.SupplierApprovalStatus;

namespace Ecommerce.Backend.Supplier.Tests.Unit;

public sealed class SupplierCollectionInformationServiceTests
{
    [Fact]
    public async Task SupplierReadsOnlyTheirOwnSavedCollectionInformation()
    {
        var ownerUserId = Guid.NewGuid();
        var owner = FakeSupplierRepository.CreateSupplier(1, SupplierApprovalStatus.Approved, "owner@example.test", applicationUserId: ownerUserId);
        owner.ReplaceCollectionInformation("42 Galle Road", "Colombo", "Use the side entrance.", DateTimeOffset.UtcNow);
        var unrelated = FakeSupplierRepository.CreateSupplier(2, SupplierApprovalStatus.Approved, "other@example.test");
        unrelated.ReplaceCollectionInformation("1 Main Street", "Kandy", null, DateTimeOffset.UtcNow);
        var service = new SupplierCollectionInformationService(new FakeSupplierRepository([owner, unrelated]));

        var result = await service.GetAsync(new AuthenticatedJwtAccount(ownerUserId, 0), default);

        Assert.NotNull(result);
        Assert.Equal("42 Galle Road", result.CollectionAddress);
        Assert.Equal("Colombo", result.CollectionDistrict);
        Assert.Equal("Use the side entrance.", result.CollectionInstructions);
        Assert.DoesNotContain("1 Main Street", result.CollectionAddress);
    }

    [Fact]
    public async Task MissingOrIneligibleSupplierCannotReadOrUpdateCollectionInformation()
    {
        var userId = Guid.NewGuid();
        var pending = FakeSupplierRepository.CreateSupplier(1, SupplierApprovalStatus.Pending, "pending@example.test", applicationUserId: userId);
        var service = new SupplierCollectionInformationService(new FakeSupplierRepository([pending]));
        var account = new AuthenticatedJwtAccount(userId, 0);
        var request = ValidRequest();

        Assert.Null(await service.GetAsync(account, default));
        Assert.Null(await service.ReplaceAsync(account, request, default));
    }

    [Fact]
    public async Task ValidUpdateIsReadableAndRepeatedUpdateIsSafe()
    {
        var userId = Guid.NewGuid();
        var supplier = FakeSupplierRepository.CreateSupplier(1, SupplierApprovalStatus.Approved, "owner@example.test", applicationUserId: userId);
        var service = new SupplierCollectionInformationService(new FakeSupplierRepository([supplier]));
        var account = new AuthenticatedJwtAccount(userId, 0);
        var request = ValidRequest();

        var first = await service.ReplaceAsync(account, request, default);
        var second = await service.ReplaceAsync(account, request, default);
        var current = await service.GetAsync(account, default);

        Assert.NotNull(first);
        Assert.NotNull(second);
        Assert.NotNull(current);
        Assert.Equal("42 Galle Road", current.CollectionAddress);
        Assert.Equal("Colombo", current.CollectionDistrict);
        Assert.Equal("Call on arrival.", current.CollectionInstructions);
    }

    [Fact]
    public void ValidatorRejectsMissingLocationConfirmationAndAcceptsValidInformation()
    {
        var validator = new SupplierCollectionInformationRequestValidator();

        Assert.False(validator.Validate(new SupplierCollectionInformationRequest("", "", null, false)).IsValid);
        Assert.True(validator.Validate(ValidRequest()).IsValid);
    }

    private static SupplierCollectionInformationRequest ValidRequest() =>
        new("42 Galle Road", "Colombo", "Call on arrival.", true);
}
